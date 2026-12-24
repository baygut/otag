import AVFoundation
import SwiftUI
import Vision

/// Looks at what the user holds up. It opens, watches the picture on this Mac, and takes a look by itself as
/// soon as something is steady and sharp. It stays open while the look is being read, so that a better one
/// can follow, and closes the moment the answer begins. Its picture can be seen under the orb all the time.
final class Camera: NSObject, ObservableObject, AVCaptureVideoDataOutputSampleBufferDelegate {
    enum Result { case picture(Data), cancelled, problem(String) }

    @Published private(set) var isOpen = false
    /// What it is doing, or what would help, in a few words.
    @Published private(set) var note = ""
    @Published private(set) var isReading = false
    /// The picture of a test feed.
    @Published private(set) var sample: NSImage?
    let session = AVCaptureSession()
    /// For tests, in place of the camera: "a.png@0,b.png@4" shows b from the fourth second on.
    private let feed: [(image: NSImage, at: Double)] = (option("--camera-file") ?? "").split(separator: ",").compactMap { part in
        let sides = part.split(separator: "@")
        return NSImage(contentsOfFile: String(sides[0])).map { ($0, sides.count > 1 ? Double(sides[1]) ?? 0 : 0) }
    }
    var isTest: Bool { !feed.isEmpty }

    private let frames = DispatchQueue(label: "otag.camera"), reader = DispatchQueue(label: "otag.camera.text")
    private var done: ((Result) -> Void)?
    private var feeding: Timer?
    /// Closed by the user while a look was being read: it must not open again by itself.
    private var refused = false
    /// Open, or opening, before anybody has asked for a look.
    private(set) var isAhead = false
    private var isStarting = false, afterStart: () -> Void = {}
    private lazy var context = CIContext()

    // Used on `frames` only.
    private var wanted = false
    private var opened = Date(), since = Date()
    private var small: [UInt8] = [], steadyFrom = Date()
    private var sharpest = 0.0
    private var letters = 0, isLooking = false
    private var sent: (small: [UInt8], letters: Int, sharp: Double)?

    /// "Cursor'uma bak", "mouse'un olduğu yer": the pointer is meant, on the screen.
    static func namesPointer(_ words: String) -> Bool {
        words.lowercased(with: Locale(identifier: "tr_TR")).split { !$0.isLetter }.contains { word in
            ["mouse", "maus", "cursor", "curser", "kursör", "kursor", "imleç", "imlec", "pointer"].contains { word.hasPrefix($0) } || ["fare", "farenin", "fareme", "faremin", "fareye", "farem"].contains(String(word))
        }
    }

    /// Words that can only mean something in front of the Mac, so the camera opens without asking the model.
    static func isMeant(_ words: String) -> Bool {
        let all = words.lowercased(with: Locale(identifier: "tr_TR")).split { !$0.isLetter }.map(String.init), said = Set(all)
        guard said.isDisjoint(with: ["ekran", "ekrana", "ekranda", "ekrandaki", "sayfa", "sayfaya", "sayfada", "screen", "page", "kapat", "iş", "işler", "işleri", "işlere", "görev", "görevler", "görevlere"]) else { return false }
        let looks: Set = ["bak", "baksana", "bakar", "bakabilir", "oku", "okur", "okusana", "okuyabilir", "ne", "nedir", "gör", "aç", "look", "read", "what", "see", "open"]
        if !said.isDisjoint(with: ["kamera", "kamerayı", "kameradan", "kameraya", "elimde", "elimdeki", "elimdekine", "elimdekini", "camera", "holding"]) { return !said.isDisjoint(with: looks) }
        if namesPointer(words) { return false }
        // "Şuna bir bak", with nothing else in it.
        let plain: Set = ["şuna", "buna", "bir", "bi", "bak", "baksana", "bakar", "mısın", "bakabilir", "misin", "hele", "ya", "hey", "otag", "lütfen", "look", "at", "this", "take", "a", "please"]
        return all.count <= 6 && said.isSubset(of: plain) && (!said.isDisjoint(with: ["şuna", "buna"]) && !said.isDisjoint(with: looks) || said.isSuperset(of: ["look", "this"]))
    }

    /// The next good look. Opens the camera when it is not open yet. Main thread; `done` comes once, there too.
    func look(_ hint: String, _ done: @escaping (Result) -> Void) {
        if refused { refused = false; done(.cancelled); return }
        self.done = done
        // Nothing has been seen yet the first time, so there is nothing to put right.
        if isOpen { want(isAhead ? "" : hint, again: !isAhead); isAhead = false; return }
        start { self.want("", again: false) }
    }

    /// Opens while they are still speaking, so that it already sees well when the sentence is over. If the rest
    /// of the sentence is about something else, `close` ends it.
    func getReady() {
        guard !isOpen, !isStarting else { return }
        isAhead = true
        start {}
        DispatchQueue.main.asyncAfter(deadline: .now() + 6) { [weak self] in if self?.isAhead == true { self?.close() } }
    }

    private func start(_ then: @escaping () -> Void) {
        if isStarting { afterStart = then; return }
        isStarting = true
        afterStart = then
        note = L("Bakıyorum, göster", "Looking, show me")
        frames.async { self.sent = nil; self.small = []; self.letters = 0; self.sharpest = 0; self.opened = Date(); self.steadyFrom = Date() }
        func started() { isStarting = false; open(); afterStart(); afterStart = {} }
        if isTest { started(); play(); return }
        AVCaptureDevice.requestAccess(for: .video) { allowed in
            DispatchQueue.main.async {
                guard allowed else { self.finish(.problem(L("Kamera izni yok. Sistem Ayarları > Gizlilik ve Güvenlik > Kamera bölümünden açabilirsin.", "No permission for the camera. You can turn it on in System Settings > Privacy & Security > Camera."))); return }
                if let problem = self.connect() { self.finish(.problem(problem)); return }
                started()
                self.frames.async { self.opened = Date(); self.session.startRunning() }
            }
        }
    }

    private func connect() -> String? {
        guard let device = AVCaptureDevice.systemPreferredCamera ?? AVCaptureDevice.default(for: .video), let input = try? AVCaptureDeviceInput(device: device) else { return L("Kamera bulamadım.", "I found no camera.") }
        session.beginConfiguration()
        defer { session.commitConfiguration() }
        session.inputs.forEach { session.removeInput($0) }
        session.outputs.forEach { session.removeOutput($0) }
        session.sessionPreset = session.canSetSessionPreset(.hd1920x1080) ? .hd1920x1080 : .high
        let output = AVCaptureVideoDataOutput()
        output.alwaysDiscardsLateVideoFrames = true
        output.setSampleBufferDelegate(self, queue: frames)
        guard session.canAddInput(input), session.canAddOutput(output) else { return L("Kamera başka bir uygulamada kullanılıyor olabilir.", "Another app may be using the camera.") }
        session.addInput(input)
        session.addOutput(output)
        return nil
    }

    private func open() { withAnimation(.spring(duration: 0.45, bounce: 0.2)) { isOpen = true } }

    private func want(_ hint: String, again: Bool) {
        isReading = false
        note = hint.isEmpty ? L("Bakıyorum, göster", "Looking, show me") : hint
        frames.async { self.wanted = true; self.since = Date(); if again { self.steadyFrom = Date(); self.sharpest = 0 } }
    }

    /// Closes at once: the answer has begun, or nobody needs it any more.
    func close() {
        (refused, isAhead) = (false, false)
        guard isOpen else { return }
        feeding?.invalidate()
        feeding = nil
        frames.async { self.wanted = false; if self.session.isRunning { self.session.stopRunning() } }
        withAnimation(.smooth(duration: 0.35)) { isOpen = false }
        isReading = false
    }

    func cancel() {
        guard isOpen else { return }
        let isWaiting = done != nil
        finish(.cancelled)
        refused = !isWaiting
    }

    private func finish(_ result: Result) {
        isStarting = false
        if case .picture = result {} else { close() }
        let then = done
        done = nil
        then?(result)
    }

    // MARK: - Watching, on this Mac

    func captureOutput(_ output: AVCaptureOutput, didOutput buffer: CMSampleBuffer, from connection: AVCaptureConnection) {
        if let pixels = CMSampleBufferGetImageBuffer(buffer) { watch(pixels) }
    }

    private func watch(_ pixels: CVPixelBuffer) {
        readLines(pixels)
        let (now, sharp) = Camera.measure(pixels), date = Date()
        // A camera needs a moment to find its light.
        guard date.timeIntervalSince(opened) > 0.6 else { small = now; steadyFrom = date; return }
        if Camera.changed(now, small) > 45 { steadyFrom = date; sharpest = 0 }
        small = now
        // The best of the last second or so; what was there before must not set the bar.
        sharpest = max(sharp, sharpest * 0.96)
        guard wanted else { return }
        let steady = date.timeIntervalSince(steadyFrom), waited = date.timeIntervalSince(since)
        if let sent {
            // The same picture again would only get the same answer.
            let isNew = Camera.changed(now, sent.small) > 14 || letters > sent.letters * 13 / 10 + 8 || sharp > sent.sharp * 1.35
            guard isNew || waited > 7 else { return }
        }
        // Text is what most looks are for, so it counts at once; a thing or an empty desk has to stay longer.
        let ready = letters >= 12 ? steady > 0.35 && sharp > sharpest * 0.9 : steady > 1.0 && sharp > sharpest * 0.9
        guard ready || waited > 8, let still = context.createCGImage(CIImage(cvPixelBuffer: pixels), from: CIImage(cvPixelBuffer: pixels).extent), let jpeg = Camera.jpeg(still) else { return }
        wanted = false
        sent = (now, letters, sharp)
        print("  camera look after \(String(format: "%.1f", waited)) s: \(letters) letters, steady \(String(format: "%.1f", steady)) s")
        DispatchQueue.main.async {
            guard self.isOpen else { return }
            self.isReading = true
            self.note = L("Yakaladım, okuyorum", "Got it, reading")
            self.finish(.picture(jpeg))
        }
    }

    /// Finds out how much text there is, to know when a look is worth taking. Nothing of it is shown or kept.
    private func readLines(_ pixels: CVPixelBuffer) {
        guard !isLooking else { return }
        isLooking = true
        reader.async {
            let request = VNRecognizeTextRequest()
            request.recognitionLevel = .fast
            request.usesLanguageCorrection = false
            try? VNImageRequestHandler(cvPixelBuffer: pixels).perform([request])
            let found = (request.results ?? []).filter { $0.confidence > 0.3 }
            let count = found.reduce(0) { $0 + ($1.topCandidates(1).first?.string.filter(\.isLetter).count ?? 0) }
            usleep(90_000)
            self.frames.async { self.letters = count; self.isLooking = false }
        }
    }

    /// A small grey copy, to notice movement, and how strongly neighbouring points differ: blur evens them out.
    private static func measure(_ pixels: CVPixelBuffer) -> (small: [UInt8], sharp: Double) {
        CVPixelBufferLockBaseAddress(pixels, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(pixels, .readOnly) }
        let planar = CVPixelBufferIsPlanar(pixels)
        guard let base = planar ? CVPixelBufferGetBaseAddressOfPlane(pixels, 0) : CVPixelBufferGetBaseAddress(pixels) else { return ([], 0) }
        let row = planar ? CVPixelBufferGetBytesPerRowOfPlane(pixels, 0) : CVPixelBufferGetBytesPerRow(pixels)
        // Packed formats: 4 bytes a point, or 2 with the light in the second.
        let step = planar ? 1 : max(1, row / max(1, CVPixelBufferGetWidth(pixels))), light = step == 1 ? 0 : 1
        let w = CVPixelBufferGetWidth(pixels), h = CVPixelBufferGetHeight(pixels), p = base.assumingMemoryBound(to: UInt8.self)
        var small: [UInt8] = []
        for y in 0..<18 { for x in 0..<32 {
            var sum = 0
            for dy in 0..<3 { for dx in 0..<3 { sum += Int(p[((y * 3 + dy) * (h - 1) / 54) * row + ((x * 3 + dx) * (w - 1) / 96) * step + light]) } }
            small.append(UInt8(sum / 9))
        } }
        var total = 0, n = 0
        for y in stride(from: h / 8, to: h * 7 / 8, by: 6) { for x in stride(from: w / 8, to: w * 7 / 8 - 2, by: 5) {
            let i = y * row + x * step + light, d = Int(p[i]) - Int(p[i + 2 * step])
            total += d * d
            n += 1
        } }
        return (small, n == 0 ? 0 : Double(total) / Double(n))
    }

    /// How many of the 576 fields look different. Counting fields finds a small thing that an average would hide.
    private static func changed(_ a: [UInt8], _ b: [UInt8]) -> Int {
        guard a.count == b.count, !a.isEmpty else { return 576 }
        return zip(a, b).reduce(0) { $0 + (abs(Int($1.0) - Int($1.1)) > 22 ? 1 : 0) }
    }

    private static func jpeg(_ image: CGImage) -> Data? {
        let scale = min(1, 1568 / CGFloat(max(image.width, image.height))), w = Int(CGFloat(image.width) * scale), h = Int(CGFloat(image.height) * scale)
        guard let c = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return nil }
        c.interpolationQuality = .high
        c.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        return c.makeImage().flatMap { NSBitmapImageRep(cgImage: $0).representation(using: .jpeg, properties: [.compressionFactor: 0.82]) }
    }

    /// Feeds test pictures through the same eyes as the camera's.
    private func play() {
        let start = Date()
        feeding = Timer.scheduledTimer(withTimeInterval: 0.07, repeats: true) { [weak self] _ in
            guard let self, let image = self.feed.last(where: { $0.at <= -start.timeIntervalSinceNow })?.image else { return }
            if self.sample !== image { self.sample = image }
            guard let picture = image.cgImage(forProposedRect: nil, context: nil, hints: nil) else { return }
            self.frames.async {
                var pixels: CVPixelBuffer?
                CVPixelBufferCreate(nil, 1600, 1000, kCVPixelFormatType_32BGRA, [kCVPixelBufferCGBitmapContextCompatibilityKey: true] as CFDictionary, &pixels)
                guard let pixels else { return }
                self.context.render(CIImage(cgImage: picture).transformed(by: CGAffineTransform(scaleX: 1600 / CGFloat(picture.width), y: 1000 / CGFloat(picture.height))), to: pixels)
                self.watch(pixels)
            }
        }
    }
}

/// What the camera sees, live, under the orb.
struct CameraCard: View {
    @ObservedObject var camera: Camera
    private let size = CGSize(width: 392, height: 246)

    var body: some View {
        ZStack(alignment: .topTrailing) {
            Group {
                if let sample = camera.sample { Image(nsImage: sample).resizable().scaledToFill() } else { Preview(session: camera.session) }
            }
            .frame(width: size.width, height: size.height).background(.black)
            .clipShape(.rect(cornerRadius: 20))
            .overlay { RoundedRectangle(cornerRadius: 20).strokeBorder(camera.isReading ? Otag.orange : .white.opacity(0.14), lineWidth: camera.isReading ? 2.5 : 1) }
            Button { camera.cancel() } label: { Image(systemName: "xmark").font(.system(size: 11, weight: .bold)).frame(width: 28, height: 28).background(Circle().fill(.black.opacity(0.5))) }
                .buttonStyle(.plain).foregroundStyle(.white).padding(10).help(L("Kamerayı kapat", "Close the camera"))
        }
        .overlay(alignment: .bottom) {
            HStack(spacing: 8) {
                Circle().fill(Otag.orange).frame(width: 7, height: 7)
                Text(camera.note).font(Type.body(13, .semibold)).lineLimit(2).contentTransition(.opacity)
            }
            .foregroundStyle(.white).padding(.horizontal, 14).padding(.vertical, 8).background(.black.opacity(0.62), in: .capsule).padding(12)
        }
        .padding(12)
        .glassEffect(.regular, in: .rect(cornerRadius: 30))
        .animation(.smooth(duration: 0.25), value: camera.isReading)
        .animation(.smooth(duration: 0.25), value: camera.note)
    }

    private struct Preview: NSViewRepresentable {
        let session: AVCaptureSession

        func makeNSView(context: Context) -> NSView {
            let view = NSView(), layer = AVCaptureVideoPreviewLayer(session: session)
            layer.videoGravity = .resizeAspectFill
            // Not mirrored: what they hold up is to be read.
            if let link = layer.connection, link.isVideoMirroringSupported { link.automaticallyAdjustsVideoMirroring = false; link.isVideoMirrored = false }
            view.layer = layer
            view.wantsLayer = true
            return view
        }
        func updateNSView(_ view: NSView, context: Context) {}
    }
}
