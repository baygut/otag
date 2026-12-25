import Foundation

/// Whisper in a helper process that stays loaded. macOS recognition garbles English terms inside
/// Turkish sentences; Whisper keeps them. Audio goes through a pipe and is never written to disk.
final class Whisper: @unchecked Sendable {
    private let queue = DispatchQueue(label: "otag.whisper")
    private var process: Process?
    private var input: FileHandle?
    private var output: FileHandle?
    private var pending = Data()

    /// Where setup.sh puts the speech files, so that the app can be anywhere. Older setups had them next to the app.
    private static var home: URL {
        if let place = ProcessInfo.processInfo.environment["OTAG_HOME"] { return URL(fileURLWithPath: place) }
        let own = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Otag/speech")
        return FileManager.default.fileExists(atPath: own.appendingPathComponent("whisper_server.py").path) ? own : Bundle.main.bundleURL.deletingLastPathComponent()
    }

    func start() {
        queue.async { [self] in
            shutDown() // When the language changed.
            if launch(), reply(within: 40)?["ready"] as? Bool == true {
                print("Whisper ready")
            } else {
                print("Whisper is not available; using macOS recognition only")
                shutDown()
            }
        }
    }

    func stop() { process?.terminate() }

    struct Result {
        let text: String
        /// 0 is certain. In tests every correct text was above -0.29 and made-up ones were mostly far below.
        let sure: Double
    }

    private var lastUse = Date.distantPast

    /// After a quiet time macOS has moved the model out of the way. Somebody begins to speak: bring it back
    /// now, while they do.
    func wakeUp() {
        queue.async { [self] in
            guard let input, -lastUse.timeIntervalSinceNow > 12 else { return }
            lastUse = Date()
            var line = [Float](repeating: 0, count: 4000).withUnsafeBytes { Data($0) }.base64EncodedData()
            line.append(0x0A)
            if (try? input.write(contentsOf: line)) != nil { _ = reply(within: 8) }
        }
    }

    /// nil means: use what macOS heard.
    func transcribe(_ samples: [Float]) async -> Result? {
        await withCheckedContinuation { done in
            queue.async { [self] in
                guard let input, samples.count > 3200 else { done.resume(returning: nil); return }
                var line = samples.withUnsafeBytes { Data($0) }.base64EncodedData()
                line.append(0x0A)
                guard (try? input.write(contentsOf: line)) != nil, let answer = reply(within: 12) else {
                    print("Whisper stopped answering; using macOS recognition")
                    shutDown()
                    done.resume(returning: nil)
                    return
                }
                lastUse = Date()
                let text = answer["text"] as? String ?? ""
                done.resume(returning: text.isEmpty ? nil : Result(text: text, sure: answer["sure"] as? Double ?? -9))
            }
        }
    }

    private func launch() -> Bool {
        let python = Whisper.home.appendingPathComponent(".venv/bin/python")
        let script = Whisper.home.appendingPathComponent("whisper_server.py")
        guard FileManager.default.isExecutableFile(atPath: python.path),
              FileManager.default.fileExists(atPath: script.path) else { return false }
        let p = Process(), stdin = Pipe(), stdout = Pipe()
        p.executableURL = python
        p.arguments = [script.path]
        p.environment = ProcessInfo.processInfo.environment.merging(["OTAG_LANG": Settings.shared.language]) { $1 }
        p.standardInput = stdin
        p.standardOutput = stdout
        p.standardError = FileHandle.nullDevice
        guard (try? p.run()) != nil else { return false }
        process = p
        input = stdin.fileHandleForWriting
        output = stdout.fileHandleForReading
        return true
    }

    private func shutDown() {
        process?.terminate()
        process = nil
        input = nil
        output = nil
        pending = Data()
    }

    private func reply(within seconds: Double) -> [String: Any]? {
        guard let output else { return nil }
        let deadline = Date().addingTimeInterval(seconds)
        while true {
            if let newline = pending.firstIndex(of: 0x0A) {
                let line = pending.subdata(in: pending.startIndex..<newline)
                pending.removeSubrange(pending.startIndex...newline)
                return try? JSONSerialization.jsonObject(with: line) as? [String: Any]
            }
            var poller = pollfd(fd: output.fileDescriptor, events: Int16(POLLIN), revents: 0)
            let left = Int32(deadline.timeIntervalSinceNow * 1000)
            guard left > 0, poll(&poller, 1, left) > 0 else { return nil }
            let data = output.availableData
            if data.isEmpty { return nil }
            pending.append(data)
        }
    }
}
