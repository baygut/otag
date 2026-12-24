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

    /// `stage` is the whole screen below the menu bar, the others fit their content.
    enum Corner { case stage, topRight(dx: CGFloat, dy: CGFloat), topLeft(dx: CGFloat, dy: CGFloat) }
    static var stageSize: CGSize {
        let area = NSScreen.main?.visibleFrame.size ?? CGSize(width: 1400, height: 800)
        return area
    }

    // macOS fades Liquid Glass, and drops its tint, in windows of apps that are not in front. Otag is never
    // in front, so it says that its glass is to be drawn as in an active window. It does not take the focus.
    @objc(_hasActiveAppearance) private var drawsAsActive: Bool { true }
    @objc(_hasActiveAppearanceIgnoringKeyFocus) private var drawsAsActiveToo: Bool { true }
    @objc(_hasKeyAppearance) private var drawsAsKey: Bool { true }
    @objc(hasKeyAppearance) private var drawsAsKeyToo: Bool { true }
    @objc(_hasActiveControls) private var drawsControlsAsActive: Bool { true }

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
        var view = AnyView(content().environment(\.colorScheme, .dark))
        if case .stage = corner {} else {
            view = AnyView(view.padding(GlassPanel.room).fixedSize().onGeometryChange(for: CGSize.self) { $0.size } action: { [weak self] in self?.fit($0) })
        }
        let host = NSHostingView(rootView: view)
        host.sizingOptions = []
        host.safeAreaRegions = []
        contentView = host
        if case .stage = corner { place() }
        NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [weak self] _ in
            if case .stage = self?.corner { self?.place() }
        }
    }

    private func place() {
        guard let area = NSScreen.main?.visibleFrame else { return }
        let size = GlassPanel.stageSize, shift = option("--shift").flatMap(Double.init) ?? 0 // For tests.
        setFrame(NSRect(x: (area.midX - size.width / 2).rounded() + shift, y: area.maxY - size.height, width: size.width, height: size.height), display: true)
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
        if case .topRight(let dx, let dy) = corner {
            origin = NSPoint(x: area.maxX - size.width - dx + GlassPanel.room, y: area.maxY - size.height - dy + GlassPanel.room)
        }
        if case .topLeft(let dx, let dy) = corner { origin = NSPoint(x: area.minX + dx - GlassPanel.room, y: area.maxY - size.height - dy + GlassPanel.room) }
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
