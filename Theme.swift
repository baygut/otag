import CoreText
import SwiftUI

/// Otag's colours and type. Text on orange is ink, never white.
enum Otag {
    static let orange = Color(hex: 0xFF6A1F)
    static let ink = Color(hex: 0x1A1714)
    static let peach = Color(hex: 0xFFE6D8)
    static let accent = Color(hex: 0xFFB48A)
    static let muted = Color(hex: 0xA9A196)
    static let green = Color(hex: 0x7FD4A8)
    static let red = Color(hex: 0xFF8A7A)
}

extension Color {
    init(hex: UInt32) {
        self.init(.sRGB, red: Double((hex >> 16) & 0xFF) / 255, green: Double((hex >> 8) & 0xFF) / 255,
                  blue: Double(hex & 0xFF) / 255, opacity: 1)
    }
}

/// Space Grotesk for headings, Inter for the rest.
enum Type {
    static func load() {
        for url in Bundle.main.urls(forResourcesWithExtension: "ttf", subdirectory: nil) ?? [] {
            CTFontManagerRegisterFontsForURL(url as CFURL, .process, nil)
        }
    }

    static func heading(_ size: CGFloat) -> Font { .custom("SpaceGrotesk-Bold", size: size) }
    static func body(_ size: CGFloat, _ weight: Font.Weight = .regular) -> Font {
        .custom(weight == .semibold ? "Inter-SemiBold" : weight == .medium ? "Inter-Medium" : "Inter-Regular", size: size)
    }
}

/// A clear, borderless window that floats over everything and does not take the front app's place.
final class GlassPanel: NSPanel {
    /// Clear room around the content. A shadow that reaches the window's edge is cut off there, and the
    /// cut shows as a square.
    static let room: CGFloat = 48

    enum Corner { case top, topRight(dx: CGFloat, dy: CGFloat), free }
    private var corner: Corner
    var takesKeys = false
    override var canBecomeKey: Bool { takesKeys }

    init<Content: View>(_ corner: Corner, clicks: Bool, @ViewBuilder content: () -> Content) {
        self.corner = corner
        super.init(contentRect: NSRect(x: 0, y: 0, width: 10, height: 10), styleMask: [.nonactivatingPanel, .borderless],
                   backing: .buffered, defer: false)
        level = .statusBar
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        ignoresMouseEvents = !clicks
        isReleasedWhenClosed = false
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        let host = NSHostingView(rootView: AnyView(content().padding(GlassPanel.room).environment(\.colorScheme, .dark).fixedSize()
            .onGeometryChange(for: CGSize.self) { $0.size } action: { [weak self] in self?.fit($0) }))
        host.sizingOptions = []
        host.safeAreaRegions = []
        contentView = host
    }

    private var fading = 0

    /// Fades the whole window, glass and shadow included. Its content must keep its size until the end:
    /// a window that shrinks while it fades cuts the content off.
    func fade(to alpha: CGFloat, over seconds: Double, then done: (() -> Void)? = nil) {
        fading += 1
        let mine = fading
        NSAnimationContext.runAnimationGroup { context in
            context.duration = seconds
            context.timingFunction = CAMediaTimingFunction(name: alpha == 0 ? .easeIn : .easeOut)
            animator().alphaValue = alpha
        } completionHandler: { [weak self] in
            // Something newer may have started; then this end no longer counts.
            if self?.fading == mine { done?() }
        }
    }

    /// Lets the window reach above the menu bar's edge; macOS would push it down.
    override func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect { frameRect }

    private func fit(_ size: CGSize) {
        guard size.width > 1, size.height > 1, let area = NSScreen.main?.visibleFrame else { return }
        var origin = frame.origin
        switch corner {
        case .top: origin = NSPoint(x: (area.midX - size.width / 2).rounded(), y: area.maxY - size.height + GlassPanel.room)
        case .topRight(let dx, let dy):
            origin = NSPoint(x: area.maxX - size.width - dx + GlassPanel.room, y: area.maxY - size.height - dy + GlassPanel.room)
        case .free: origin.y = frame.maxY - size.height // Dragged by the user: keep the top edge.
        }
        if case .topRight = corner, isMovableByWindowBackground { corner = .free }
        setFrame(NSRect(origin: origin, size: size), display: true)
    }
}

/// Buttons on glass. The system's glass buttons fade when their window is not the active one, and
/// Otag's windows never are, so these keep their own colours.
struct OtagButton: ButtonStyle {
    enum Kind { case plain, main, round }
    var kind = Kind.plain

    func makeBody(configuration: Configuration) -> some View { Look(configuration: configuration, kind: kind) }

    private struct Look: View {
        let configuration: Configuration
        let kind: Kind
        @State private var over = false

        var body: some View {
            configuration.label
                .foregroundStyle(kind == .main ? Otag.ink : .white)
                .padding(.horizontal, kind == .round ? 0 : 13).padding(.vertical, kind == .round ? 0 : 7)
                .frame(width: kind == .round ? 24 : nil, height: kind == .round ? 24 : nil)
                .background(Capsule().fill(kind == .main ? Otag.orange : .white.opacity(over ? 0.24 : 0.14)))
                .overlay(Capsule().strokeBorder(.white.opacity(kind == .main ? 0.35 : 0.16), lineWidth: 0.7))
                .brightness(kind == .main && over ? 0.06 : 0)
                .scaleEffect(configuration.isPressed ? 0.95 : 1)
                .contentShape(Capsule())
                .onHover { over = $0 }
                .animation(.easeOut(duration: 0.12), value: over)
        }
    }
}
