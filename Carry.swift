import SwiftUI

/// Where the orb lives and how it moves. Held for a moment it lifts off and follows the hand like a drop: it
/// stretches when it is fast, drags a tail of glass behind it, and wobbles when it comes to rest. The corners
/// and the middles of the edges pull it in gently.
final class Carry: ObservableObject {
    enum Spot: String, CaseIterable { case topLeft, top, topRight, left, right, bottomLeft, bottom, bottomRight }

    /// Where the orb stays, for everything that is laid out around it. Changes only when it comes to rest.
    @Published private(set) var home = CGPoint(x: 280, y: 40)
    @Published private(set) var isCarried = false
    /// The magnet it is close to.
    @Published private(set) var near: Spot?
    let motion = Motion()
    /// Only the moving parts look at this, up to 120 times a second.
    final class Motion: ObservableObject {
        @Published var at = CGPoint(x: 280, y: 40)
        @Published var tail = CGPoint(x: 280, y: 40)
        /// How much longer than wide it is, and in which direction.
        @Published var stretch = 0.0
        @Published var angle = 0.0
        @Published var isMoving = false
        var drop: Drop { Drop(stretch: stretch, angle: angle) }
        /// The light inside lags behind the glass, in parts of the orb's width.
        var lean = CGVector.zero
    }

    var onRest: () -> Void = {}
    private var area = CGSize(width: 1512, height: 883), size = 60.0
    private var place = option("--orb-at") ?? UserDefaults.standard.string(forKey: "orb.place") ?? Spot.top.rawValue
    private var hand = CGPoint.zero, grip = CGVector.zero, target = CGPoint.zero
    private var speed = CGVector.zero, tailSpeed = CGVector.zero, stretchSpeed = 0.0
    private var link: CADisplayLink?
    private var last = 0.0
    private static let reach = 130.0

    // MARK: - Places

    func spot(_ s: Spot) -> CGPoint {
        let side = 12 + size / 2, top = 10 + size / 2, bottom = area.height - 12 - size / 2
        let x: Double = switch s { case .topLeft, .left, .bottomLeft: side; case .top, .bottom: area.width / 2; default: area.width - side }
        let y: Double = switch s { case .topLeft, .top, .topRight: top; case .left, .right: area.height / 2; default: bottom }
        return CGPoint(x: x, y: y)
    }

    /// The screen or the orb changed its size.
    func fit(_ area: CGSize, _ size: Double) {
        guard area.width > 100, area != self.area || size != self.size || home == CGPoint(x: 280, y: 40) else { return }
        (self.area, self.size) = (area, size)
        guard !isCarried else { return }
        settle(resolve())
    }

    private func resolve() -> CGPoint {
        if let s = Spot(rawValue: place) { return spot(s) }
        let parts = place.split(separator: ",").compactMap { Double($0) }
        return parts.count == 2 ? inside(CGPoint(x: parts[0] * area.width, y: parts[1] * area.height)) : spot(.top)
    }

    private func inside(_ p: CGPoint) -> CGPoint {
        let edge = 6 + size / 2
        return CGPoint(x: min(area.width - edge, max(edge, p.x)), y: min(area.height - edge, max(edge, p.y)))
    }

    private func settle(_ p: CGPoint) {
        (motion.at, motion.tail, target, home) = (p, p, p, p)
        (motion.stretch, motion.lean, motion.isMoving) = (0, .zero, false)
        onRest()
    }

    // MARK: - The hand

    func lift(at hand: CGPoint) {
        self.hand = hand
        grip = CGVector(dx: motion.at.x - hand.x, dy: motion.at.y - hand.y)
        target = motion.at
        withAnimation(.spring(duration: 0.35, bounce: 0.35)) { isCarried = true }
        NSHapticFeedbackManager.defaultPerformer.perform(.levelChange, performanceTime: .now)
        run()
    }

    func move(to hand: CGPoint) {
        self.hand = hand
        let free = inside(CGPoint(x: hand.x + grip.dx, y: hand.y + grip.dy))
        let (closest, away) = magnet(for: free)
        guard away < Carry.reach else { target = free; setNear(nil); return }
        // Barely felt at the rim, firm close by, and never so firm that the hand cannot leave.
        let t = 1 - away / Carry.reach, pull = t * t * (3 - 2 * t) * 0.9, s = spot(closest)
        target = CGPoint(x: free.x + (s.x - free.x) * pull, y: free.y + (s.y - free.y) * pull)
        setNear(closest)
    }

    func drop() {
        let free = inside(CGPoint(x: hand.x + grip.dx, y: hand.y + grip.dy)), (closest, away) = magnet(for: free)
        if away < Carry.reach { target = spot(closest); place = closest.rawValue } else {
            target = free
            place = String(format: "%.4f,%.4f", free.x / area.width, free.y / area.height)
        }
        if option("--store") == nil { UserDefaults.standard.set(place, forKey: "orb.place") }
        setNear(nil)
        home = target // Its answers wait where it is going, not where it was.
        withAnimation(.spring(duration: 0.4, bounce: 0.3)) { isCarried = false }
    }

    private func magnet(for p: CGPoint) -> (Spot, Double) {
        Spot.allCases.map { ($0, hypot(spot($0).x - p.x, spot($0).y - p.y)) }.min { $0.1 < $1.1 }!
    }

    private func setNear(_ s: Spot?) {
        guard s != near else { return }
        if s != nil { NSHapticFeedbackManager.defaultPerformer.perform(.alignment, performanceTime: .now) }
        withAnimation(.spring(duration: 0.4, bounce: 0.3)) { near = s }
    }

    // MARK: - The drop

    private func run() {
        guard link == nil else { return }
        motion.isMoving = true
        last = 0
        link = NSScreen.main?.displayLink(target: self, selector: #selector(tick))
        link?.add(to: .main, forMode: .common)
    }

    @objc private func tick(_ link: CADisplayLink) {
        let frame = last == 0 ? 1 / 60 : min(0.04, link.timestamp - last)
        last = link.timestamp
        var push = CGVector.zero
        // Small steps keep the springs calm whatever the screen's rate is.
        let steps = 4, dt = frame / Double(steps)
        for _ in 0..<steps {
            // In the hand it follows closely; let go, it glides in and overshoots a little.
            let (k, c) = isCarried ? (520.0, 36.0) : (150.0, 15.0)
            push = CGVector(dx: k * (target.x - motion.at.x) - c * speed.dx, dy: k * (target.y - motion.at.y) - c * speed.dy)
            speed = CGVector(dx: speed.dx + push.dx * dt, dy: speed.dy + push.dy * dt)
            motion.at = CGPoint(x: motion.at.x + speed.dx * dt, y: motion.at.y + speed.dy * dt)
            let pull = CGVector(dx: 190 * (motion.at.x - motion.tail.x) - 21 * tailSpeed.dx, dy: 190 * (motion.at.y - motion.tail.y) - 21 * tailSpeed.dy)
            tailSpeed = CGVector(dx: tailSpeed.dx + pull.dx * dt, dy: tailSpeed.dy + pull.dy * dt)
            motion.tail = CGPoint(x: motion.tail.x + tailSpeed.dx * dt, y: motion.tail.y + tailSpeed.dy * dt)
            // Its own spring lets the shape swing past round and back when it stops.
            let fast = hypot(speed.dx, speed.dy)
            stretchSpeed += (260 * (min(0.34, fast / 3600) - motion.stretch) - 11 * stretchSpeed) * dt
            motion.stretch += stretchSpeed * dt
        }
        let fast = hypot(speed.dx, speed.dy)
        if fast > 30 { motion.angle = atan2(speed.dy, speed.dx) }
        func lag(_ v: Double, _ now: Double) -> Double { now + (min(0.17, max(-0.17, -v / 26_000)) - now) * (1 - exp(-frame * 14)) }
        motion.lean = CGVector(dx: lag(push.dx, motion.lean.dx), dy: lag(push.dy, motion.lean.dy))
        guard !isCarried, fast < 3, hypot(target.x - motion.at.x, target.y - motion.at.y) < 0.4, abs(motion.stretch) < 0.004, abs(stretchSpeed) < 0.05,
              hypot(motion.tail.x - motion.at.x, motion.tail.y - motion.at.y) < 0.8 else { return }
        link.invalidate()
        self.link = nil
        (speed, tailSpeed, stretchSpeed) = (.zero, .zero, 0)
        settle(target)
    }
}

/// The orb at its place, with everything that makes it feel like a liquid.
struct OrbSpot: View {
    @ObservedObject var model: Hud.Model
    let carry: Carry
    @ObservedObject var motion: Carry.Motion
    let size: CGFloat
    let click: () -> Void
    @State private var held: DispatchWorkItem?
    @State private var began: CGPoint?

    var body: some View {
        ZStack {
            if motion.isMoving { Drops(carry: carry, motion: motion, size: size).transition(.opacity) }
            Orb(mood: model.mood, voice: { [model] in (model.level, model.tones) }, size: size, drop: motion.drop, flow: { [motion] in (motion.lean, motion.drop) })
                .overlay(alignment: .bottomTrailing) {
                    if model.jobs > 0 {
                        Text("\(model.jobs)").font(Type.body(10, .semibold)).foregroundStyle(Otag.ink)
                            .frame(width: 17, height: 17).background(Circle().fill(Otag.peach)).offset(x: 9 - size * 0.08, y: 6 - size * 0.08)
                            .transition(.scale)
                    }
                }
                .contentShape(Circle())
                .gesture(DragGesture(minimumDistance: 0, coordinateSpace: .named("stage")).onChanged(changed).onEnded(ended))
                .modifier(Hot(name: "mark", model: model))
                .help(L("Tıkla: sustur veya dinlet. Basılı tut: taşı.", "Click to pause or listen. Hold to move."))
                .position(motion.at)
        }
    }

    private func changed(_ g: DragGesture.Value) {
        if carry.isCarried { carry.move(to: g.location); return }
        if began == nil {
            began = g.startLocation
            let item = DispatchWorkItem { if began != nil { carry.lift(at: g.startLocation) } }
            held = item
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.28, execute: item)
        } else if hypot(g.translation.width, g.translation.height) > 12 {
            // Pulling already says what they want.
            held?.cancel()
            carry.lift(at: g.location)
        }
    }

    private func ended(_ g: DragGesture.Value) {
        held?.cancel()
        began = nil
        if carry.isCarried { carry.drop() } else { click() }
    }
}

/// The glass around a moving orb: a skin that trails a tail, and a small drop at each place that pulls. Glass
/// in one container flows together where it comes close.
private struct Drops: View {
    @ObservedObject var carry: Carry
    @ObservedObject var motion: Carry.Motion
    let size: CGFloat

    var body: some View {
        GlassEffectContainer(spacing: 36) {
            ZStack {
                ForEach(Carry.Spot.allCases, id: \.self) { spot in
                    let isNear = carry.near == spot, d = carry.isCarried ? (isNear ? size * 0.9 : 16) : 1
                    Color.clear.frame(width: d, height: d).glassEffect(.regular, in: .circle).opacity(carry.isCarried ? 1 : 0).position(carry.spot(spot))
                }
                Color.clear.frame(width: size * 0.52, height: size * 0.52).glassEffect(.regular, in: .circle).position(motion.tail)
                Color.clear.frame(width: size * 1.12 * Drop.room, height: size * 1.12 * Drop.room).glassEffect(.regular, in: motion.drop).position(motion.at)
            }
        }
        .allowsHitTesting(false)
    }
}
