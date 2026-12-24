import AppKit
import SwiftUI

enum Mood { case idle, working, question, muted, problem }

/// Otag's orb: warm light in a ball of clear Liquid Glass. The light stays smaller than the glass, and the
/// system bends it, and the screen behind it, at the rim. No shine or shadow is drawn here.
///
/// It drifts while it waits, opens into five lights that follow the voice, glows and fades like a lantern while it
/// thinks, bows toward its question, and sinks when it does not listen.
struct Orb: View {
    let mood: Mood
    /// How loud the voice is and its five tones from low to high, 0 to 1. Asked for at each frame, so that
    /// a voice does not make SwiftUI lay the window out again and again.
    var voice: () -> (level: Double, tones: [Double]) = { (0, []) }
    var size: CGFloat = 44
    /// Its shape while it is moved. The light inside asks for it at each frame, as for the voice.
    var drop = Drop()
    var flow: () -> (lean: CGVector, drop: Drop) = { (.zero, Drop()) }
    @Environment(\.accessibilityReduceMotion) private var still

    var body: some View {
        ZStack {
            Lights(mood: mood, voice: voice, still: still, flow: flow).frame(width: size * 0.94, height: size * 0.94)
            // A turned or scaled view would swell the glass, so the glass gets the shape itself.
            if drop.isRound { Color.clear.frame(width: size, height: size).glassEffect(.clear.interactive(), in: .circle) } else {
                Color.clear.frame(width: size * Drop.room, height: size * Drop.room).glassEffect(.clear, in: drop)
            }
        }
        .frame(width: size, height: size)
        .accessibilityElement()
        .accessibilityLabel(mood == .muted ? L("Otag dinlemiyor", "Otag is not listening") : mood == .working ? L("Otag düşünüyor", "Otag is thinking") : mood == .question ? L("Otag soruyor", "Otag is asking") : L("Otag dinliyor", "Otag is listening"))
    }
}

/// A ball that moves: longer along its way, thinner across it, and drawn out to a tail behind.
struct Drop: Shape, Equatable {
    /// How much bigger than the ball its frame is, so that a long drop fits.
    static let room: CGFloat = 1.6
    var stretch = 0.0, angle = 0.0
    var isRound: Bool { abs(stretch) < 0.012 }

    func path(in rect: CGRect) -> Path {
        let r = rect.width / Drop.room / 2, long = 1 + stretch, taper = max(0, stretch) * 0.85
        let points = (0..<40).map { i -> CGPoint in
            let t = Double(i) / 40 * 2 * .pi, x = r * long * cos(t), y = r / long * sin(t) * (1 + taper * cos(t))
            return CGPoint(x: rect.midX + x * cos(angle) - y * sin(angle), y: rect.midY + x * sin(angle) + y * cos(angle))
        }
        var path = Path()
        func middle(_ i: Int) -> CGPoint { let a = points[i % 40], b = points[(i + 1) % 40]; return CGPoint(x: (a.x + b.x) / 2, y: (a.y + b.y) / 2) }
        path.move(to: middle(39))
        for i in 0..<40 { path.addQuadCurve(to: middle(i), control: points[i]) }
        path.closeSubpath()
        return path
    }
}

/// The light under the glass, drawn straight into a layer. SwiftUI only hears about a new mood.
private struct Lights: NSViewRepresentable {
    let mood: Mood
    let voice: () -> (level: Double, tones: [Double])
    let still: Bool
    let flow: () -> (lean: CGVector, drop: Drop)

    func makeNSView(context: Context) -> LightsView { LightsView() }
    func updateNSView(_ view: LightsView, context: Context) {
        (view.mood, view.voice, view.still, view.flow) = (mood, voice, still, flow)
        view.wake()
    }
}

private final class LightsView: NSView {
    var mood = Mood.muted
    var voice: () -> (level: Double, tones: [Double]) = { (0, []) }
    var still = false
    var flow: () -> (lean: CGVector, drop: Drop) = { (.zero, Drop()) }
    private let glow = CALayer()
    private let motion = OrbMotion()
    private var link: CADisplayLink?
    private var fast = false
    private var slosh = CGVector.zero
    private var shape = CGAffineTransform.identity

    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        glow.masksToBounds = true
        layer?.addSublayer(glow)
    }
    required init?(coder: NSCoder) { nil }

    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    override func layout() {
        super.layout()
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        glow.setAffineTransform(.identity)
        glow.frame = bounds
        glow.cornerRadius = bounds.width / 2
        CATransaction.commit()
        wake()
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        link?.invalidate()
        link = nil
        guard window != nil else { return }
        link = displayLink(target: self, selector: #selector(tick))
        pace(fast: false)
        link?.add(to: .main, forMode: .common)
    }

    func wake() { link?.isPaused = false }

    /// Slow drifting needs few frames; a voice needs all of them.
    private func pace(fast: Bool) {
        self.fast = fast
        link?.preferredFrameRateRange = fast ? CAFrameRateRange(minimum: 40, maximum: 60, preferred: 60) : CAFrameRateRange(minimum: 15, maximum: 24, preferred: 24)
    }

    @objc private func tick(_ link: CADisplayLink) {
        guard window?.occlusionState.contains(.visible) == true else { return }
        let sound = voice()
        motion.step(link.timestamp, mood, sound.level, sound.tones, still: still)
        let quick = mood == .working || mood == .question || sound.level > 0.05 || motion.isChanging
        if quick != fast { pace(fast: quick) }
        let (lean, drop) = flow(), moves = lean != .zero || !drop.isRound
        slosh = lean
        shape = drop.isRound ? .identity : CGAffineTransform(rotationAngle: -drop.angle).scaledBy(x: 1 + drop.stretch, y: 1 / (1 + drop.stretch)).rotated(by: drop.angle)
        if moves, !fast { pace(fast: true) }
        draw()
        if motion.asleep, !moves { link.isPaused = true }
    }

    private func draw() {
        let scale = window?.backingScaleFactor ?? 2, w = Int((bounds.width * scale).rounded())
        guard w > 1, let space = CGColorSpace(name: CGColorSpace.sRGB),
              let c = CGContext(data: nil, width: w, height: w, bitsPerComponent: 8, bytesPerRow: 0, space: space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return }
        // y grows downward in the motion's numbers.
        c.translateBy(x: 0, y: CGFloat(w))
        c.scaleBy(x: CGFloat(w), y: -CGFloat(w))
        c.setBlendMode(.plusLighter)
        for light in motion.lights where light.shine > 0.01 && light.w > 0.01 {
            c.saveGState()
            c.translateBy(x: 0.5 + light.x + slosh.dx, y: 0.5 + light.y + slosh.dy)
            c.scaleBy(x: 1, y: max(0.02, light.h / light.w))
            if let glow = CGGradient(colorSpace: space, colorComponents: colors(light.shine), locations: [0, 0.30, 0.62, 0.84, 1], count: 5) {
                c.drawRadialGradient(glow, startCenter: .zero, startRadius: 0, endCenter: .zero, endRadius: light.w / 2, options: [])
            }
            c.restoreGState()
        }
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        glow.contents = c.makeImage()
        glow.setAffineTransform(shape)
        CATransaction.commit()
    }

    /// From white heat to orange; red when something is wrong, grey when it sleeps.
    private func colors(_ shine: Double) -> [CGFloat] {
        let warm: [SIMD3<Double>] = [[1, 0.973, 0.918], [1, 0.784, 0.408], [1, 0.455, 0.149], [1, 0.29, 0.165], [1, 0.29, 0.165]]
        let red: [SIMD3<Double>] = [[1, 0.90, 0.88], [1, 0.52, 0.45], [0.90, 0.20, 0.22], [0.72, 0.10, 0.18], [0.72, 0.10, 0.18]]
        let clear = [1, 1, 1, 0.35, 0]
        return (0..<5).flatMap { i -> [CGFloat] in
            let m = warm[i] + (red[i] - warm[i]) * motion.alarm
            let grey = SIMD3(repeating: m.x * 0.2126 + m.y * 0.7152 + m.z * 0.0722)
            let c = grey + (m - grey) * motion.color
            return [c.x, c.y, c.z, clear[i] * shine]
        }
    }
}

/// Every state only says where five soft lights should be. The lights ease there frame by frame, so one
/// state melts into the next, whatever comes after what.
final class OrbMotion {
    /// Places and sizes are parts of the orb's width; y grows downward.
    struct Light { var x = 0.0, y = 0.0, w = 0.1, h = 0.1, shine = 0.0 }

    private(set) var lights = [Light](repeating: Light(), count: 5)
    private(set) var color = 1.0, alarm = 0.0, asleep = false
    /// While the lights are on their way from one state to the next.
    private(set) var isChanging = false
    private var level = 0.0, tones = [Double](repeating: 0, count: 5)
    private var last: Double?, t = Double.random(in: 0...9)
    /// Until when the voice still counts as heard: the gaps between words must not close the row of lights.
    private var hearing = 0.0

    func step(_ now: Double, _ mood: Mood, _ loud: Double, _ voice: [Double], still: Bool) {
        let dt = min(0.05, max(0, now - (last ?? now)))
        last = now
        if !still { t += dt }
        func ease(_ v: inout Double, _ goal: Double, _ rate: Double) { v += (goal - v) * (1 - exp(-dt * rate)) }
        ease(&level, loud, loud > level ? 16 : 5)
        for i in 0..<5 {
            let goal = i < voice.count ? voice[i] : loud
            ease(&tones[i], goal, goal > tones[i] ? 18 : 7)
        }
        if (mood == .idle || mood == .question) && level > 0.16 { hearing = now + 0.65 }
        let goal = aim(mood, heard: now < hearing && mood != .muted)
        for i in 0..<5 {
            ease(&lights[i].x, goal[i].x, 9)
            ease(&lights[i].y, goal[i].y, 9)
            ease(&lights[i].w, goal[i].w, 9)
            ease(&lights[i].h, goal[i].h, 9)
            ease(&lights[i].shine, goal[i].shine, 9)
        }
        ease(&color, mood == .muted ? 0.18 : 1, 4)
        ease(&alarm, mood == .problem ? 1 : 0, 5)
        isChanging = (0..<5).contains { abs(lights[$0].shine - goal[$0].shine) > 0.03 || abs(lights[$0].w - goal[$0].w) > 0.03 }
        // Nothing moves in a sleeping orb, so it need not be drawn again.
        asleep = mood == .muted && abs(color - 0.18) < 0.004 && abs(lights[0].y - goal[0].y) < 0.002 && lights[1].shine < 0.01
    }

    private func aim(_ mood: Mood, heard: Bool) -> [Light] {
        // Lights that are not needed wait, dark, in the middle.
        var l = [Light](repeating: Light(w: 0.30, h: 0.30), count: 5)
        if heard && mood != .working {
            for i in 0..<5 { l[i] = Light(x: (Double(i) - 2) * 0.150, w: 0.20, h: 0.20 + tones[i] * 0.74, shine: 1) }
            return l
        }
        switch mood {
        case .idle:
            l[0] = Light(x: sin(t * 0.62) * 0.13, y: sin(t * 1.24) * 0.07, w: 0.68, h: 0.68 + sin(t * 1.5) * 0.03, shine: 1)
        case .working:
            // A lantern: one light that slowly opens and closes, with a halo that follows.
            let open = pow(0.5 - 0.5 * cos(t * 2.6), 1.4)
            l[0] = Light(w: 0.34 + open * 0.52, h: 0.34 + open * 0.52, shine: 1)
            l[1] = Light(w: 0.62 + open * 0.42, h: 0.62 + open * 0.42, shine: 0.30 + open * 0.25)
        case .question:
            let nod = 0.5 + 0.5 * sin(t * 3.6)
            l[0] = Light(y: 0.14 + nod * 0.10, w: 0.58, h: 0.52 - nod * 0.04, shine: 1)
            l[1] = Light(y: -0.12, w: 0.34, h: 0.30, shine: 0.45)
        case .muted:
            l[0] = Light(y: 0.36, w: 0.86, h: 0.56, shine: 0.85)
        case .problem:
            l[0] = Light(w: 0.64 + sin(t * 5) * 0.05, h: 0.64 + sin(t * 5) * 0.05, shine: 1)
        }
        return l
    }
}
