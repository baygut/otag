import AppKit

/// A pen for the screen. Everything it draws looks drawn by hand: lines waver, are gone over twice, and
/// appear stroke by stroke. It points things out in the user's apps, and it draws whatever they ask for.
/// Clicks go through, and no app is changed.
final class Ink {
    static let shared = Ink()
    enum Kind: String { case highlight, underline, circle, arrow }

    /// Marks on the user's apps go away by themselves or when things move. Drawings stay until removed.
    private enum Sheet { case marks, art }

    private var panels: [(sheet: Sheet, panel: NSPanel)] = []
    private var fade: DispatchWorkItem?
    /// Strokes wait for the one before, as one hand can only draw one at a time.
    private var penFree: [Bool: CFTimeInterval] = [:]
    private var canvas: (frame: CGRect, screen: NSScreen)?

    static let colors: [String: UInt32] = [
        "orange": 0xFF6A1F, "red": 0xE5383B, "green": 0x2FA84F, "darkgreen": 0x1B7F3B, "blue": 0x4A90D9, "navy": 0x2F5FA8,
        "yellow": 0xFFC83D, "pink": 0xF06BA8, "violet": 0x9B6BDF, "brown": 0x9A5B34, "white": 0xFFFFFF, "black": 0x1A1714,
        "gray": 0x9A948A, "skin": 0xF2C6A0, "sky": 0x7CC8F2, "gold": 0xE8A81C,
    ]

    static func color(_ name: String) -> NSColor? {
        let hex = colors[name.lowercased()] ?? (name.hasPrefix("#") && name.count == 7 ? UInt32(name.dropFirst(), radix: 16) : nil)
        return hex.map { NSColor(srgbRed: CGFloat($0 >> 16 & 255) / 255, green: CGFloat($0 >> 8 & 255) / 255, blue: CGFloat($0 & 255) / 255, alpha: 1) }
    }

    var isShowing: Bool { !panels.isEmpty }
    var hasArt: Bool { panels.contains { $0.sheet == .art } }

    func clear() {
        clearMarks()
        remove(.art)
        canvas = nil
    }

    func clearMarks() {
        fade?.cancel()
        remove(.marks)
    }

    private func remove(_ sheet: Sheet) {
        for item in panels where item.sheet == sheet {
            NSAnimationContext.runAnimationGroup { $0.duration = 0.3; item.panel.animator().alphaValue = 0 } completionHandler: { item.panel.orderOut(nil) }
        }
        panels.removeAll { $0.sheet == sheet }
        penFree[sheet == .art] = nil
    }

    // MARK: - Pointing things out

    /// `rect` is in Accessibility coordinates: origin at the top left of the main screen.
    func draw(_ kind: Kind, around rect: CGRect, label: String, seconds: Double = 15) {
        guard let main = NSScreen.screens.first else { return }
        let target = NSRect(x: rect.minX, y: main.frame.maxY - rect.maxY, width: rect.width, height: rect.height)
        let screen = NSScreen.screens.first { $0.frame.contains(NSPoint(x: target.midX, y: target.midY)) } ?? main
        let layer = layer(.marks, on: screen)
        let box = target.offsetBy(dx: -screen.frame.minX, dy: -screen.frame.minY)
        let color = Ink.color("orange")!
        var labelAt = CGPoint(x: box.minX, y: box.maxY + 10)
        let path = CGMutablePath()
        switch kind {
        case .highlight: path.addRoundedRect(in: box.insetBy(dx: -6, dy: -6), cornerWidth: 9, cornerHeight: 9)
        case .underline:
            path.move(to: CGPoint(x: box.minX - 3, y: box.minY - 4))
            path.addQuadCurve(to: CGPoint(x: box.maxX + 5, y: box.minY - 3), control: CGPoint(x: box.midX, y: box.minY - 8))
        case .circle:
            // A hand goes a little past where it started, and not quite on the same line.
            let r = CGSize(width: box.width / 2 + max(11, box.width * 0.1), height: box.height / 2 + max(9, box.height * 0.25))
            for i in 0...64 {
                let a = 2.2 + Double(i) / 64 * 2 * .pi * 1.09, grow = 0.96 + Double(i) / 64 * 0.08
                let p = CGPoint(x: box.midX + cos(a) * r.width * grow, y: box.midY + sin(a) * r.height * grow)
                i == 0 ? path.move(to: p) : path.addLine(to: p)
            }
            labelAt.y += r.height - box.height / 2
        case .arrow:
            // Come from the side of the screen that has more room.
            let fromLeft = box.midX > screen.frame.width / 2, fromBelow = box.midY > screen.frame.height / 2
            let tip = CGPoint(x: box.width < 80 ? box.midX : box.midX + (fromLeft ? -40 : 40), y: fromBelow ? box.minY - 5 : box.maxY + 5)
            let tail = CGPoint(x: tip.x + (fromLeft ? -86 : 86), y: tip.y + (fromBelow ? -74 : 74)), bend = CGPoint(x: tip.x, y: tail.y)
            path.move(to: tail)
            path.addQuadCurve(to: tip, control: bend)
            let angle = atan2(tip.y - bend.y, tip.x - bend.x)
            for side in [CGFloat.pi * 0.82, -CGFloat.pi * 0.82] {
                path.move(to: tip)
                path.addLine(to: CGPoint(x: tip.x + cos(angle + side) * 17, y: tip.y + sin(angle + side) * 17))
            }
            labelAt = CGPoint(x: tail.x - (fromLeft ? 60 : 0), y: tail.y + (fromBelow ? -30 : 6))
        }
        stroke(path, color, 3.2, in: layer, art: false)
        if !label.isEmpty { write(String(label.prefix(70)), at: labelAt, size: 19, color, in: layer, art: false) }
        fade?.cancel()
        let item = DispatchWorkItem { [weak self] in self?.clearMarks() }
        fade = item
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds, execute: item)
    }

    // MARK: - Drawing on request

    /// Opens a square sheet, 1000 by 1000 with the origin at the top left, somewhere on the screen.
    func open(_ place: String, size: String, over control: CGRect? = nil) {
        guard let screen = NSScreen.main else { return }
        let area = screen.visibleFrame.offsetBy(dx: -screen.frame.minX, dy: -screen.frame.minY).insetBy(dx: 24, dy: 20)
        let share: CGFloat = ["small": 0.36, "medium": 0.62, "big": 0.85, "full": 1][size] ?? 0.7
        let side = min(area.height, area.width) * share
        var spot = CGPoint(x: area.midX, y: area.midY)
        if place.contains("left") { spot.x = area.minX + side / 2 }
        if place.contains("right") { spot.x = area.maxX - side / 2 }
        if place.contains("top") { spot.y = area.maxY - side / 2 }
        if place.contains("bottom") { spot.y = area.minY + side / 2 }
        var frame = CGRect(x: spot.x - side / 2, y: spot.y - side / 2, width: side, height: side)
        if let control, let main = NSScreen.screens.first {
            let c = CGRect(x: control.minX - screen.frame.minX, y: main.frame.maxY - control.maxY - screen.frame.minY, width: control.width, height: control.height)
            let s = max(80, min(c.width, c.height))
            frame = CGRect(x: c.midX - s / 2, y: c.midY - s / 2, width: s, height: s)
        }
        canvas = (frame, screen)
    }

    /// An SVG path in sheet coordinates. `shade` fills it with pencil hatching.
    func pen(_ svg: String, _ color: NSColor, width: Double, shade: Bool) -> Bool {
        if canvas == nil { open("center", size: "medium") }
        guard let canvas, let path = SVGPath.parse(svg) else { return false }
        let k = canvas.frame.width / 1000
        var place = CGAffineTransform(a: k, b: 0, c: 0, d: -k, tx: canvas.frame.minX, ty: canvas.frame.maxY)
        guard let real = path.copy(using: &place) else { return false }
        let layer = layer(.art, on: canvas.screen)
        if shade { hatch(real, color, in: layer) } else { stroke(real, color, max(1.6, width * Double(k) * 1.4), in: layer, art: true) }
        return true
    }

    /// The drawing on the screen as a picture with a clear background, cut to its sheet.
    func picture() -> Data? {
        guard let canvas, let layer = panels.first(where: { $0.sheet == .art && $0.panel.frame == canvas.screen.frame })?.panel.contentView?.layer else { return nil }
        let frame = canvas.frame.insetBy(dx: -14, dy: -14), scale: CGFloat = 2
        guard let context = CGContext(data: nil, width: Int(frame.width * scale), height: Int(frame.height * scale), bitsPerComponent: 8, bytesPerRow: 0,
                                      space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        context.scaleBy(x: scale, y: scale)
        context.translateBy(x: -frame.minX, y: -frame.minY)
        layer.render(in: context)
        return context.makeImage().flatMap { NSBitmapImageRep(cgImage: $0).representation(using: .png, properties: [:]) }
    }

    /// A drawing on its sheet of paper, for places where a clear background would swallow the lines.
    static func onPaper(_ png: Data) -> Data? {
        guard let drawing = NSBitmapImageRep(data: png)?.cgImage else { return nil }
        let edge = max(drawing.width, drawing.height) / 16, w = drawing.width + 2 * edge, h = drawing.height + 2 * edge
        guard let context = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        context.setFillColor(CGColor(srgbRed: 0.984, green: 0.969, blue: 0.941, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: w, height: h))
        context.draw(drawing, in: CGRect(x: edge, y: edge, width: drawing.width, height: drawing.height))
        return context.makeImage().flatMap { NSBitmapImageRep(cgImage: $0).representation(using: .png, properties: [:]) }
    }

    func letters(_ text: String, x: Double, y: Double, size: Double, _ color: NSColor) {
        if canvas == nil { open("center", size: "medium") }
        guard let canvas else { return }
        let k = canvas.frame.width / 1000
        write(text, at: CGPoint(x: canvas.frame.minX + x * k, y: canvas.frame.maxY - y * k), size: max(12, size * k), color,
              in: layer(.art, on: canvas.screen), art: true)
    }

    // MARK: - The hand

    private func layer(_ sheet: Sheet, on screen: NSScreen) -> CALayer {
        if let layer = panels.first(where: { $0.sheet == sheet && $0.panel.frame == screen.frame })?.panel.contentView?.layer { return layer }
        let panel = NSPanel(contentRect: screen.frame, styleMask: [.nonactivatingPanel, .borderless], backing: .buffered, defer: false)
        panel.setFrame(screen.frame, display: false)
        // Above every app, below what Otag says: a big drawing must not cover the answer.
        panel.level = NSWindow.Level(rawValue: NSWindow.Level.statusBar.rawValue - 1)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.ignoresMouseEvents = true
        panel.isReleasedWhenClosed = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        panel.contentView?.wantsLayer = true
        panel.orderFrontRegardless()
        panels.append((sheet, panel))
        return panel.contentView!.layer!
    }

    /// When the pen is free, and keeps it for `length` seconds. A long queue is drawn faster.
    private func turn(_ length: Double, art: Bool) -> (start: CFTimeInterval, length: Double) {
        let now = CACurrentMediaTime(), start = max(now, penFree[art] ?? 0)
        let quick = start - now > 2.5 ? length * 0.45 : length
        penFree[art] = start + quick * 0.85
        return (start, quick)
    }

    private func stroke(_ path: CGPath, _ color: NSColor, _ width: Double, in parent: CALayer, art: Bool) {
        let lines = Hand.lines(path)
        let total = lines.reduce(0) { $0 + Hand.length($1) }
        guard total > 0.5 else { return }
        let time = turn(min(0.9, max(0.09, total / 1500)), art: art)
        // The first pass is the line, the second a lighter one just beside it.
        for (pass, strength) in [(0, 1.0), (1, 0.55)] {
            let line = CAShapeLayer()
            line.path = Hand.waver(lines, by: min(2.6, 0.7 + total / 700), aside: pass == 0 ? 0 : 0.9)
            line.fillColor = nil
            line.strokeColor = color.withAlphaComponent(strength).cgColor
            line.lineWidth = pass == 0 ? width : width * 0.7
            line.lineCap = .round
            line.lineJoin = .round
            if pass == 0 { shadow(line) }
            parent.addSublayer(line)
            animate(line, start: time.start + Double(pass) * 0.03, length: time.length)
        }
    }

    /// Pencil shading: one long zigzag inside the shape, over a solid lighter wash of the same colour.
    private func hatch(_ path: CGPath, _ color: NSColor, in parent: CALayer) {
        let box = path.boundingBox
        guard box.width > 2, box.height > 2 else { return }
        let gap = max(3.2, min(8, min(box.width, box.height) / 13)), slope = 0.75
        let zigzag = CGMutablePath()
        var offset = -box.height * slope, down = true
        while offset < box.width {
            let low = CGPoint(x: box.minX + offset, y: box.minY - 3), high = CGPoint(x: box.minX + offset + box.height * slope, y: box.maxY + 3)
            if zigzag.isEmpty { zigzag.move(to: down ? high : low) }
            zigzag.addLine(to: down ? low : high)
            offset += gap
            down.toggle()
        }
        let time = turn(min(1, max(0.2, Double(box.width * box.height) / 60000)), art: true)
        func mask() -> CAShapeLayer { let m = CAShapeLayer(); m.path = Hand.waver(Hand.lines(path), by: 1.2, aside: 0); return m }
        let wash = CAShapeLayer()
        wash.path = path
        // Solid, so that what is behind a shape does not show through it.
        wash.fillColor = (color.blended(withFraction: 0.42, of: .white) ?? color).cgColor
        parent.addSublayer(wash)
        let appear = CABasicAnimation(keyPath: "opacity")
        appear.fromValue = 0
        appear.beginTime = time.start
        appear.duration = time.length
        appear.fillMode = .backwards
        wash.add(appear, forKey: nil)
        let group = CALayer(), line = CAShapeLayer()
        group.mask = mask()
        line.path = Hand.waver(Hand.lines(zigzag), by: 1.3, aside: 0)
        line.fillColor = nil
        line.strokeColor = color.withAlphaComponent(0.9).cgColor
        line.lineWidth = gap * 0.42
        line.lineJoin = .round
        group.addSublayer(line)
        parent.addSublayer(group)
        animate(line, start: time.start, length: time.length)
    }

    private func write(_ text: String, at point: CGPoint, size: Double, _ color: NSColor, in parent: CALayer, art: Bool) {
        let font = NSFont(name: "BradleyHandITCTT-Bold", size: size) ?? .systemFont(ofSize: size, weight: .semibold)
        let string = NSAttributedString(string: text, attributes: [.font: font, .foregroundColor: color])
        let box = string.size(), time = turn(min(0.8, Double(text.count) * 0.04), art: art)
        let holder = CALayer()
        holder.frame = CGRect(x: min(max(6, point.x), parent.bounds.width - box.width - 12), y: min(max(6, point.y - (art ? box.height / 2 : 0)), parent.bounds.height - box.height - 6),
                              width: box.width + 8, height: box.height + 4)
        if !art { // On top of an app, words need paper behind them.
            holder.frame = holder.frame.insetBy(dx: -7, dy: -3)
            let paper = CAShapeLayer()
            paper.path = Hand.waver(Hand.lines(CGPath(roundedRect: holder.bounds, cornerWidth: 9, cornerHeight: 9, transform: nil)), by: 1, aside: 0)
            paper.fillColor = NSColor(srgbRed: 1, green: 0.985, blue: 0.95, alpha: 0.97).cgColor
            shadow(paper)
            holder.addSublayer(paper)
        }
        let words = CATextLayer()
        words.string = string
        words.frame = CGRect(x: art ? 0 : 9, y: art ? 0 : 3, width: box.width + 6, height: box.height + 2)
        words.contentsScale = NSScreen.main?.backingScaleFactor ?? 2
        if art { shadow(words) }
        holder.addSublayer(words)
        holder.setAffineTransform(CGAffineTransform(rotationAngle: CGFloat.random(in: -0.025...0.025)))
        parent.addSublayer(holder)
        let appear = CABasicAnimation(keyPath: "opacity")
        appear.fromValue = 0
        appear.beginTime = time.start
        appear.duration = max(0.15, time.length)
        appear.fillMode = .backwards
        holder.add(appear, forKey: nil)
    }

    private func shadow(_ layer: CALayer) {
        layer.shadowColor = NSColor.black.cgColor
        layer.shadowOpacity = 0.28
        layer.shadowRadius = 2
        layer.shadowOffset = CGSize(width: 0, height: -1)
    }

    private func animate(_ line: CAShapeLayer, start: CFTimeInterval, length: Double) {
        let draw = CABasicAnimation(keyPath: "strokeEnd")
        draw.fromValue = 0
        draw.toValue = 1
        draw.beginTime = start
        draw.duration = length
        draw.fillMode = .backwards
        draw.timingFunction = CAMediaTimingFunction(name: .easeInEaseOut)
        line.add(draw, forKey: nil)
        // A round cap would show as a dot before the pen gets there.
        let hide = CABasicAnimation(keyPath: "opacity")
        hide.fromValue = 0
        hide.toValue = 0
        hide.duration = max(0.001, start - CACurrentMediaTime())
        line.add(hide, forKey: nil)
    }
}

/// Turns exact shapes into lines a hand would make.
private enum Hand {
    /// Evenly spaced points along every part of a path.
    static func lines(_ path: CGPath) -> [[CGPoint]] {
        var all: [[CGPoint]] = [], now: [CGPoint] = [], first = CGPoint.zero
        func to(_ steps: Int, _ at: (CGFloat) -> CGPoint) { for i in 1...max(1, steps) { now.append(at(CGFloat(i) / CGFloat(max(1, steps)))) } }
        path.applyWithBlock { element in
            let p = element.pointee.points, last = now.last ?? .zero
            func steps(_ ends: CGPoint...) -> Int { Int(ends.reduce((last, 0.0)) { ($1, $0.1 + hypot($1.x - $0.0.x, $1.y - $0.0.y)) }.1 / 7) }
            switch element.pointee.type {
            case .moveToPoint:
                if now.count > 1 { all.append(now) }
                first = p[0]
                now = [p[0]]
            case .addLineToPoint:
                let a = p[0]
                to(steps(a)) { t in CGPoint(x: last.x + (a.x - last.x) * t, y: last.y + (a.y - last.y) * t) }
            case .addQuadCurveToPoint:
                let c = p[0], a = p[1]
                to(steps(c, a)) { t in let u = 1 - t
                    return CGPoint(x: u * u * last.x + 2 * u * t * c.x + t * t * a.x, y: u * u * last.y + 2 * u * t * c.y + t * t * a.y) }
            case .addCurveToPoint:
                let c = p[0], d = p[1], a = p[2]
                to(steps(c, d, a)) { t in let u = 1 - t
                    return CGPoint(x: u * u * u * last.x + 3 * u * u * t * c.x + 3 * u * t * t * d.x + t * t * t * a.x,
                                   y: u * u * u * last.y + 3 * u * u * t * c.y + 3 * u * t * t * d.y + t * t * t * a.y) }
            case .closeSubpath:
                let a = first
                if hypot(a.x - last.x, a.y - last.y) > 0.5 { to(steps(a)) { t in CGPoint(x: last.x + (a.x - last.x) * t, y: last.y + (a.y - last.y) * t) } }
            @unknown default: break
            }
        }
        if now.count > 1 { all.append(now) }
        return all
    }

    static func length(_ line: [CGPoint]) -> Double { zip(line, line.dropFirst()).reduce(0) { $0 + hypot($1.1.x - $1.0.x, $1.1.y - $1.0.y) } }

    /// Slow drift along the line, not jitter: a hand wanders, it does not shake.
    static func waver(_ lines: [[CGPoint]], by amount: Double, aside: Double) -> CGPath {
        let path = CGMutablePath()
        for line in lines {
            let a = Double.random(in: 0...6.28), b = Double.random(in: 0...6.28), c = Double.random(in: 0...6.28), d = Double.random(in: 0...6.28)
            let long = Double.random(in: 70...120), short = Double.random(in: 24...38)
            let shift = CGPoint(x: Double.random(in: -aside...aside), y: Double.random(in: -aside...aside))
            var s = 0.0, moved: [CGPoint] = []
            for (i, p) in line.enumerated() {
                if i > 0 { s += hypot(p.x - line[i - 1].x, p.y - line[i - 1].y) }
                let x = sin(s / long * 6.28 + a) * 0.75 + sin(s / short * 6.28 + b) * 0.3
                let y = sin(s / long * 5.7 + c) * 0.75 + sin(s / short * 6.6 + d) * 0.3
                moved.append(CGPoint(x: p.x + x * amount + shift.x, y: p.y + y * amount + shift.y))
            }
            path.move(to: moved[0])
            if moved.count < 3 { moved.dropFirst().forEach { path.addLine(to: $0) }; continue }
            // Through the middle of each pair, so that corners soften slightly.
            for i in 1..<(moved.count - 1) {
                path.addQuadCurve(to: CGPoint(x: (moved[i].x + moved[i + 1].x) / 2, y: (moved[i].y + moved[i + 1].y) / 2), control: moved[i])
            }
            path.addLine(to: moved[moved.count - 1])
        }
        return path
    }
}

/// The path language of SVG, which language models already write well.
enum SVGPath {
    static func parse(_ text: String) -> CGPath? {
        var numbers: [Double] = [], command: Character = " ", found = false
        let path = CGMutablePath()
        var at = CGPoint.zero, start = CGPoint.zero, control: CGPoint?, before: Character = " "
        let need: [Character: Int] = ["M": 2, "L": 2, "H": 1, "V": 1, "C": 6, "S": 4, "Q": 4, "T": 2, "A": 7, "Z": 0]

        func run() {
            let kind = Character(command.uppercased()), relative = command.isLowercase
            guard let count = need[kind], numbers.count >= count, kind == "M" || found else { numbers = []; return }
            let n = numbers
            numbers = []
            func point(_ i: Int) -> CGPoint { CGPoint(x: n[i] + (relative ? at.x : 0), y: n[i + 1] + (relative ? at.y : 0)) }
            var next = at, handle: CGPoint?
            switch kind {
            case "M": next = point(0); path.move(to: next); start = next; found = true; command = relative ? "l" : "L"
            case "L": next = point(0); path.addLine(to: next)
            case "H": next.x = n[0] + (relative ? at.x : 0); path.addLine(to: next)
            case "V": next.y = n[0] + (relative ? at.y : 0); path.addLine(to: next)
            case "C": next = point(4); handle = point(2); path.addCurve(to: next, control1: point(0), control2: handle!)
            case "S":
                let c = "CS".contains(before) ? control.map { CGPoint(x: 2 * at.x - $0.x, y: 2 * at.y - $0.y) } ?? at : at
                next = point(2); handle = point(0); path.addCurve(to: next, control1: c, control2: handle!)
            case "Q": next = point(2); handle = point(0); path.addQuadCurve(to: next, control: handle!)
            case "T":
                handle = "QT".contains(before) ? control.map { CGPoint(x: 2 * at.x - $0.x, y: 2 * at.y - $0.y) } ?? at : at
                next = point(0); path.addQuadCurve(to: next, control: handle!)
            case "A": next = point(5); arc(path, from: at, to: next, rx: n[0], ry: n[1], turn: n[2] * .pi / 180, large: n[3] != 0, sweep: n[4] != 0)
            case "Z": path.closeSubpath(); next = start
            default: break
            }
            at = next
            control = handle
            before = kind
        }

        var token = ""
        func flush() {
            guard !token.isEmpty else { return }
            if let v = Double(token) { numbers.append(v) }
            token = ""
            if let count = need[Character(command.uppercased())], count > 0, numbers.count == count { run() }
        }
        for ch in text {
            if ch.isLetter, ch != "e", need[Character(ch.uppercased())] != nil {
                flush()
                command = ch
                numbers = []
                if ch == "Z" || ch == "z" { run() }
            } else if ch.isNumber || ch == "." && !token.contains(".") || ch == "e" { token.append(ch) } else if ch == "-" {
                if token.last != "e" { flush() }
                token.append(ch)
            } else if ch == "." { flush(); token = "." } else { flush() }
        }
        flush()
        return found && !path.isEmpty ? path : nil
    }

    private static func arc(_ path: CGMutablePath, from a: CGPoint, to b: CGPoint, rx: Double, ry: Double, turn: Double, large: Bool, sweep: Bool) {
        var rx = abs(rx), ry = abs(ry)
        guard rx > 0, ry > 0, a != b else { path.addLine(to: b); return }
        let dx = (a.x - b.x) / 2, dy = (a.y - b.y) / 2
        let x = cos(turn) * dx + sin(turn) * dy, y = -sin(turn) * dx + cos(turn) * dy
        let grow = x * x / (rx * rx) + y * y / (ry * ry)
        if grow > 1 { rx *= grow.squareRoot(); ry *= grow.squareRoot() }
        let under = rx * rx * y * y + ry * ry * x * x
        let k = (large == sweep ? -1 : 1) * max(0, (rx * rx * ry * ry - under) / under).squareRoot()
        let cx = k * rx * y / ry, cy = -k * ry * x / rx
        let center = CGPoint(x: cos(turn) * cx - sin(turn) * cy + (a.x + b.x) / 2, y: sin(turn) * cx + cos(turn) * cy + (a.y + b.y) / 2)
        let from = atan2((y - cy) / ry, (x - cx) / rx)
        var sweepAngle = atan2((-y - cy) / ry, (-x - cx) / rx) - from
        if sweep && sweepAngle < 0 { sweepAngle += 2 * .pi }
        if !sweep && sweepAngle > 0 { sweepAngle -= 2 * .pi }
        for i in 1...24 {
            let t = from + sweepAngle * Double(i) / 24
            path.addLine(to: CGPoint(x: center.x + rx * cos(t) * cos(turn) - ry * sin(t) * sin(turn), y: center.y + rx * cos(t) * sin(turn) + ry * sin(t) * cos(turn)))
        }
    }
}
