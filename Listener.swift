import Accelerate
import AVFoundation
import Speech

/// Listens from the moment it starts and hands over one utterance at each pause.
/// Speech is turned into text on this Mac; audio never leaves it. macOS gives live words and finds the
/// pauses, Whisper gives the final text.
final class Listener: @unchecked Sendable {
    /// Live words, then the finished utterance and how long after the last word it was handed over.
    var onPartial: (String) -> Void = { _ in }
    /// The words, the delay, the other recognizer's version when it differs, and whether both were unsure.
    var onUtterance: (String, Double, String?, Bool) -> Void = { _, _, _, _ in }
    /// Says whether these words are already a clear command, so Whisper is not needed.
    var isClear: (String) -> Bool = { _ in false }
    /// Finds a command at the end of the live words that must not wait for a pause, such as "videoyu
    /// durdur". With a video playing there may never be a pause.
    /// A sentence just ended; its final text comes a moment later.
    var onPause: () -> Void = {}
    /// How loud the voice is, 0 to 1, for the orb.
    /// The second value is the voice from low to high, five numbers from 0 to 1.
    var onLevel: (Double, [Double]) -> Void = { _, _ in }
    var urgent: (String) -> String? = { _ in nil }
    var onProblem: (String) -> Void = { _ in }
    /// While the page flows, a lone "dur" must be known at once.
    var inHurry: () -> Bool = { false }

    /// How long a pause ends a command. People stop to think in a long sentence, rarely in a short one.
    private static func pause(after words: String) -> Double {
        words.split(separator: " ").count <= 3 ? 0.8 : 1.3
    }
    private let whisper: Whisper
    private let locale: Locale
    private let hints: [String]
    private var engine = AVAudioEngine()
    private let lock = NSLock()
    private var analyzer: SpeechAnalyzer?
    private var format: AVAudioFormat?
    private var converter: AVAudioConverter?
    private var feed: AsyncStream<AnalyzerInput>.Continuation?

    // Guarded by `lock`.
    private var settled = ""
    private var live = ""
    private var lastChange = Date.distantPast
    private var lastLoud = Date.distantPast
    private var noise: Float = 0.005
    private var fed = 0.0        // seconds of audio given to the recognizer
    private var cutoff = 0.0     // text for audio before this was already handed over
    private var muted = false
    /// The last minute of sound at 16 kHz, for Whisper.
    private var samples: [Float] = []
    private var speechStart: Int?
    private let tones = Tones()
    private var handedOver = (words: "", at: Date.distantPast)
    /// Whisper starts at the first quiet moment, so its answer is mostly ready when the pause ends.
    private var early: (sound: Date, text: Task<Whisper.Result?, Never>)?
    private let whisperFormat = AVAudioFormat(commonFormat: .pcmFormatFloat32, sampleRate: 16000,
                                              channels: 1, interleaved: false)!
    private var whisperConverter: AVAudioConverter?

    init(locale: String, hints: [String], whisper: Whisper) {
        self.whisper = whisper
        self.locale = Locale(identifier: locale)
        self.hints = hints
    }

    var isMuted: Bool { lock.withLock { muted } }

    /// Closes the microphone, not just the results: words said meanwhile must neither be kept nor come
    /// back later as one long command.
    func setMuted(_ on: Bool) {
        lock.withLock {
            muted = on
            clear()
            samples = []
        }
        microphone.async { [self] in
            guard usesMicrophone else { return }
            if on {
                letGo()
            } else {
                do { try tap() } catch { onProblem("microphone lost: \(error.localizedDescription)") }
            }
        }
        if on { Task { [analyzer] in try? await analyzer?.finalize(through: nil) } }
    }

    /// Ends for good, so that another one, for another language, can take the microphone.
    func stop() {
        ended = true
        lock.withLock { muted = true }
        microphone.sync {
            guard usesMicrophone else { return }
            usesMicrophone = false
            letGo()
        }
        feed?.finish()
        Task { [analyzer] in await analyzer?.cancelAndFinishNow() }
    }

    /// Gives the sound back as it was. Echo cancellation puts the Mac's sound into the mode of a phone call, and
    /// it stays there, narrow and from one side, for as long as the engine exists, even when it is stopped.
    private func letGo() {
        let input = engine.inputNode
        input.removeTap(onBus: 0)
        engine.stop()
        if input.isVoiceProcessingEnabled { try? input.setVoiceProcessingEnabled(false) }
        engine.reset()
        engine = AVAudioEngine()
    }

    /// Starting and stopping the engine takes a moment and must not overlap.
    private let microphone = DispatchQueue(label: "otag.microphone")
    private var usesMicrophone = false
    private var ended = false

    /// `file` replaces the microphone, for tests; it is played in at normal speed.
    func start(file: URL? = nil) async throws {
        let transcriber = DictationTranscriber(locale: locale, preset: .progressiveLongDictation)
        if let install = try await AssetInventory.assetInstallationRequest(supporting: [transcriber]) {
            try await install.downloadAndInstall()
        }
        let analyzer = SpeechAnalyzer(modules: [transcriber])
        let context = AnalysisContext()
        context.contextualStrings[.general] = hints
        try await analyzer.setContext(context)
        format = await SpeechAnalyzer.bestAvailableAudioFormat(compatibleWith: [transcriber])
        let (stream, feed) = AsyncStream.makeStream(of: AnalyzerInput.self)
        self.feed = feed
        self.analyzer = analyzer
        try await analyzer.start(inputSequence: stream)

        Task { [weak self] in
            do {
                for try await result in transcriber.results {
                    self?.receive(String(result.text.characters), final: result.isFinal,
                                  end: result.range.end.seconds)
                }
            } catch { if self?.ended == false { self?.onProblem("speech recognition stopped: \(error.localizedDescription)") } }
        }
        Task { [weak self] in
            while let self {
                try? await Task.sleep(for: .milliseconds(50))
                self.checkPause()
            }
        }
        if let file { try play(file) } else { try openMicrophone() }
    }

    private func openMicrophone() throws {
        NotificationCenter.default.addObserver(forName: .AVAudioEngineConfigurationChange, object: nil,
                                               queue: nil) { [weak self] note in
            // Headphones plugged in or out: the old tap has the wrong format.
            self?.microphone.async {
                guard let self, !self.isMuted, note.object as? AVAudioEngine === self.engine else { return }
                do { try self.tap() } catch { self.onProblem("microphone lost: \(error.localizedDescription)") }
            }
        }
        usesMicrophone = true
        try microphone.sync { try tap() }
    }

    private func tap() throws {
        let input = engine.inputNode
        input.removeTap(onBus: 0)
        // Takes the speakers' sound, from any app, out of the microphone. Without it a video drowns the user.
        if !input.isVoiceProcessingEnabled {
            do {
                try input.setVoiceProcessingEnabled(true)
                // Do not turn the video down all the time just because the microphone is open.
                input.voiceProcessingOtherAudioDuckingConfiguration =
                    .init(enableAdvancedDucking: true, duckingLevel: .min)
            } catch { print("No echo cancellation: \(error.localizedDescription)") }
        }
        converter = nil
        whisperConverter = nil
        let native = input.outputFormat(forBus: 0)
        guard native.sampleRate > 0, native.channelCount > 0 else {
            throw NSError(domain: "Otag", code: 1, userInfo: [NSLocalizedDescriptionKey: "no microphone found"])
        }
        input.installTap(onBus: 0, bufferSize: 2048, format: native) { [weak self] buffer, _ in
            if let voice = Listener.firstChannel(of: buffer) { self?.take(voice) }
        }
        engine.prepare()
        try engine.start()
    }

    /// With voice processing the input has several channels, and only the first is the cleaned voice.
    private static func firstChannel(of buffer: AVAudioPCMBuffer) -> AVAudioPCMBuffer? {
        guard buffer.format.channelCount > 1 else { return buffer }
        guard let mono = AVAudioFormat(standardFormatWithSampleRate: buffer.format.sampleRate, channels: 1),
              let out = AVAudioPCMBuffer(pcmFormat: mono, frameCapacity: buffer.frameLength),
              let from = buffer.floatChannelData?[0], let to = out.floatChannelData?[0] else { return nil }
        to.update(from: from, count: Int(buffer.frameLength))
        out.frameLength = buffer.frameLength
        return out
    }

    private func play(_ url: URL) throws {
        let file = try AVAudioFile(forReading: url)
        Thread.detachNewThread { [weak self] in
            let native = file.processingFormat
            while let self, let buffer = AVAudioPCMBuffer(pcmFormat: native, frameCapacity: 2048),
                  (try? file.read(into: buffer)) != nil, buffer.frameLength > 0 {
                self.take(buffer)
                usleep(UInt32(Double(buffer.frameLength) / native.sampleRate * 1_000_000))
            }
            // Keep feeding silence, as a real microphone would.
            while let self, let quiet = AVAudioPCMBuffer(pcmFormat: native, frameCapacity: 2048) {
                quiet.frameLength = 2048
                self.take(quiet)
                usleep(UInt32(2048 / native.sampleRate * 1_000_000))
            }
        }
    }

    private func take(_ buffer: AVAudioPCMBuffer) {
        guard let format, let feed, buffer.frameLength > 0, !isMuted else { return }
        if let raw = buffer.floatChannelData?[0] {
            var sum: Float = 0
            for i in 0..<Int(buffer.frameLength) { sum += raw[i] * raw[i] }
            let level = (sum / Float(buffer.frameLength)).squareRoot()
            onLevel(min(1, max(0, Double(20 * log10(max(level, 1e-6)) + 50) / 38)), tones.measure(raw, Int(buffer.frameLength), buffer.format.sampleRate))
            if whisperConverter == nil { whisperConverter = AVAudioConverter(from: buffer.format, to: whisperFormat) }
            let sound = whisperConverter.flatMap { Listener.convert(buffer, with: $0) }
            lock.withLock {
                // The floor drops at once and rises slowly, so it follows the room and not the voice.
                noise = level < noise ? max(level, 0.0005) : noise * 1.002
                if level > max(noise * 3, 0.004) {
                    lastLoud = Date()
                    // A little earlier than the first loud moment, or the first consonant is lost.
                    if speechStart == nil {
                        speechStart = max(0, samples.count - 6400)
                        whisper.wakeUp()
                    }
                } else if -lastLoud.timeIntervalSinceNow > 3, (settled + live).isEmpty {
                    speechStart = nil // It was a noise, not words.
                }
                if let sound, let data = sound.floatChannelData?[0] {
                    samples.append(contentsOf: UnsafeBufferPointer(start: data, count: Int(sound.frameLength)))
                    let extra = samples.count - 960_000
                    if extra > 16_000 {
                        samples.removeFirst(extra)
                        speechStart = speechStart.map { max(0, $0 - extra) }
                    }
                }
            }
        }
        if converter == nil { converter = AVAudioConverter(from: buffer.format, to: format) }
        guard let converter, let out = Listener.convert(buffer, with: converter) else { return }
        lock.withLock { fed += Double(out.frameLength) / format.sampleRate }
        feed.yield(AnalyzerInput(buffer: out))
    }

    private static func convert(_ buffer: AVAudioPCMBuffer, with converter: AVAudioConverter) -> AVAudioPCMBuffer? {
        let ratio = converter.outputFormat.sampleRate / buffer.format.sampleRate
        guard let out = AVAudioPCMBuffer(pcmFormat: converter.outputFormat,
                                         frameCapacity: AVAudioFrameCount(Double(buffer.frameLength) * ratio) + 64)
        else { return nil }
        var given = false
        converter.convert(to: out, error: nil) { _, status in
            status.pointee = given ? .noDataNow : .haveData
            defer { given = true }
            return given ? nil : buffer
        }
        return out.frameLength > 0 ? out : nil
    }

    private static func same(_ a: String, _ b: String) -> Bool {
        func bare(_ s: String) -> String {
            s.lowercased(with: Locale(identifier: "tr_TR")).filter { $0.isLetter || $0.isNumber }
        }
        return bare(a) == bare(b)
    }

    /// Call with the lock held.
    private func clear() {
        settled = ""
        live = ""
        cutoff = fed
        speechStart = nil
        early = nil
    }

    private func receive(_ text: String, final: Bool, end: Double) {
        let words: String? = lock.withLock {
            // Late results for words that were already handed over.
            if muted || end <= cutoff + 0.05 { return nil }
            let before = settled + live
            if final { settled += text; live = "" } else { live = text }
            let now = settled + live
            if now != before { lastChange = Date() }
            return now
        }
        guard let words, !words.trimmingCharacters(in: .whitespaces).isEmpty else { return }
        if let command = urgent(words) {
            lock.withLock { clear() }
            onUtterance(command, 0, nil, false)
            Task { [analyzer] in try? await analyzer?.finalize(through: nil) }
        } else {
            onPartial(words)
        }
    }

    /// Whisper is the better one, but after a quiet time, or on a busy Mac, it can take seconds to get going.
    /// Then what macOS heard has to do.
    private static func value(of task: Task<Whisper.Result?, Never>, within seconds: Double) async -> Whisper.Result? {
        await withCheckedContinuation { (done: CheckedContinuation<Whisper.Result?, Never>) in
            let lock = NSLock()
            var isOver = false
            func end(_ result: Whisper.Result?, late: Bool) {
                guard lock.withLock({ defer { isOver = true }; return !isOver }) else { return }
                if late { print("  whisper is late; going on with macOS") }
                done.resume(returning: result)
            }
            Task { end(await task.value, late: false) }
            DispatchQueue.global().asyncAfter(deadline: .now() + seconds) { end(nil, late: true) }
        }
    }

    /// Call with the lock held.
    private func transcribeSoFar() -> Task<Whisper.Result?, Never> {
        let sound = Array(samples[(speechStart ?? max(0, samples.count - 160_000))...])
        return Task { [whisper] in await whisper.transcribe(sound) }
    }

    private var hurried = Date.distantPast

    private func checkPause() {
        // macOS keeps a short word to itself until more follows, unless it is told that this was all.
        if inHurry() {
            let sound = lock.withLock { lastLoud }
            if sound != hurried, -sound.timeIntervalSinceNow > 0.22 {
                hurried = sound
                Task { [analyzer] in try? await analyzer?.finalize(through: nil) }
            }
        }
        let done: (words: String, delay: Double, text: Task<Whisper.Result?, Never>)? = lock.withLock {
            let words = (settled + live).trimmingCharacters(in: .whitespacesAndNewlines)
            guard !words.isEmpty else { return nil }
            let sinceText = -lastChange.timeIntervalSinceNow, sinceSound = -lastLoud.timeIntervalSinceNow
            // In dead silence macOS makes up short words, mostly "evet" and "hayır". Nobody said them.
            if sinceSound > sinceText + 3, words.split(separator: " ").count <= 2 {
                if sinceText > 0.25 { print("  made up in silence: \(words)"); clear() }
                return nil
            }
            let pause = Listener.pause(after: words)
            if sinceSound > 0.35, early?.sound != lastLoud { early = (lastLoud, transcribeSoFar()) }
            // In a noisy room the level never drops, so settled text alone is enough after a while.
            guard (sinceSound > pause && sinceText > 0.25) || sinceText > pause + 1.5 else { return nil }
            let text = early?.sound == lastLoud ? early!.text : transcribeSoFar()
            clear()
            // The recognizer sometimes reports the same words again just after they were handed over.
            if words == handedOver.words, -handedOver.at.timeIntervalSinceNow < 3 { return nil }
            handedOver = (words, Date())
            return (words, min(sinceSound, sinceText + pause), text)
        }
        guard let done else { return }
        let ended = Date()
        onPause()
        // Whisper makes things up for very short sounds: "Teams'i aç" became "Team Search".
        if isClear(done.words) || !done.words.contains(" ") {
            onUtterance(done.words, done.delay, nil, false)
        } else {
            Task { [onUtterance] in
                let better = await Listener.value(of: done.text, within: 1.0)
                let delay = done.delay - ended.timeIntervalSinceNow
                guard let better else { onUtterance(done.words, delay, nil, false); return }
                print("  whisper \(better.sure): \(better.text) | macOS: \(done.words)")
                let differs = !Listener.same(better.text, done.words)
                func count(_ s: String) -> Int { s.split(separator: " ").count }
                if differs, better.sure < -1 {
                    // Pure invention, such as French for a mumbled "şunu sil"; it would only mislead.
                    onUtterance(done.words, delay, nil, true)
                } else if differs, better.sure < -0.29 || count(better.text) * 2 < count(done.words) {
                    onUtterance(done.words, delay, better.text, better.sure < -0.6)
                } else {
                    onUtterance(better.text, delay, differs ? done.words : nil, false)
                }
            }
        }
        Task { [analyzer] in try? await analyzer?.finalize(through: nil) }
    }
}

/// Splits sound into five bands of a voice, from its hum to its hiss.
private final class Tones {
    private let count = 1024
    private let setup = vDSP_create_fftsetup(10, FFTRadix(kFFTRadix2))
    private var window = [Float](repeating: 0, count: 1024)
    private let edges: [Double] = [90, 260, 620, 1400, 3000, 6800]
    /// High tones carry far less energy, so they are lifted to move as much as the low ones.
    private let lift: [Double] = [0, 3, 8, 13, 17]

    init() { vDSP_hann_window(&window, 1024, Int32(vDSP_HANN_NORM)) }
    deinit { if let setup { vDSP_destroy_fftsetup(setup) } }

    func measure(_ samples: UnsafePointer<Float>, _ length: Int, _ rate: Double) -> [Double] {
        guard let setup, length >= count else { return [] }
        var real = [Float](repeating: 0, count: count / 2), imaginary = real, power = real, shaped = [Float](repeating: 0, count: count)
        vDSP_vmul(samples + (length - count), 1, window, 1, &shaped, 1, vDSP_Length(count))
        real.withUnsafeMutableBufferPointer { r in
            imaginary.withUnsafeMutableBufferPointer { i in
                var split = DSPSplitComplex(realp: r.baseAddress!, imagp: i.baseAddress!)
                shaped.withUnsafeBytes { vDSP_ctoz($0.bindMemory(to: DSPComplex.self).baseAddress!, 2, &split, 1, vDSP_Length(count / 2)) }
                vDSP_fft_zrip(setup, &split, 1, 10, FFTDirection(FFT_FORWARD))
                vDSP_zvmags(&split, 1, &power, 1, vDSP_Length(count / 2))
            }
        }
        return (0..<5).map { band in
            let from = max(1, Int(edges[band] / rate * Double(count))), to = min(count / 2, max(from + 1, Int(edges[band + 1] / rate * Double(count))))
            let sum = power[from..<to].reduce(0, +)
            let loud = 10 * log10(Double(sum) / Double(count * count) + 1e-10) + lift[band]
            return min(1, max(0, (loud + 54) / 38))
        }
    }
}
