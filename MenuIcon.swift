import AppKit

/// The brand's fox head as a vector, in one colour that macOS picks to match the menu bar.
enum MenuIcon {
    static func image(muted: Bool) -> NSImage {
        let height = 18.0
        guard let url = Bundle.main.url(forResource: "MenuIcon", withExtension: "pdf"), let fox = NSImage(contentsOf: url) else {
            return NSImage(systemSymbolName: muted ? "mic.slash" : "mic.fill", accessibilityDescription: nil) ?? NSImage()
        }
        let size = NSSize(width: (height * fox.size.width / fox.size.height).rounded(), height: height)
        let image = NSImage(size: size, flipped: false) { rect in
            fox.draw(in: rect)
            if muted {
                let line = NSBezierPath()
                line.move(to: NSPoint(x: rect.minX + 1.5, y: rect.minY + 1.5))
                line.line(to: NSPoint(x: rect.maxX - 1.5, y: rect.maxY - 1.5))
                line.lineCapStyle = .round
                NSGraphicsContext.current?.compositingOperation = .destinationOut
                line.lineWidth = 4.4
                line.stroke()
                NSGraphicsContext.current?.compositingOperation = .sourceOver
                NSColor.black.set()
                line.lineWidth = 1.6
                line.stroke()
            }
            return true
        }
        image.isTemplate = true
        return image
    }
}
