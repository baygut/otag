import SwiftUI

enum Mood { case idle, working, question, muted, problem }

/// The voice orb: liquid light in a glass ball. It breathes while it waits, swells with the voice,
/// swirls while it works, and pulses when it has a question.
struct Orb: View {
    let mood: Mood
    /// 0 to 1.
    let level: Double
    var size: CGFloat = 40

    private var colors: [Color] {
        switch mood {
        case .muted: return [Color(hex: 0x6B655C), Color(hex: 0x4A453E), Color(hex: 0x8A8378)]
        case .problem: return [Color(hex: 0xE5484D), Color(hex: 0x8F1D22), Color(hex: 0xFF9C8F)]
        case .question: return [Color(hex: 0xFFC53D), Otag.orange, Otag.peach]
        default: return [Otag.orange, Color(hex: 0xE23D0B), Color(hex: 0xFFC08F)]
        }
    }

    var body: some View {
        TimelineView(.animation(minimumInterval: 1 / 40, paused: mood == .muted)) { time in
            let t = time.date.timeIntervalSinceReferenceDate
            let speed = mood == .working ? 2.6 : 0.8 + level * 1.6
            let breath = mood == .question ? 0.07 * (0.5 + 0.5 * sin(t * 4)) : 0.025 * (0.5 + 0.5 * sin(t * 1.4))
            Canvas { context, box in
                let r = box.width / 2
                context.fill(Path(ellipseIn: CGRect(origin: .zero, size: box)), with: .color(colors[1]))
                context.addFilter(.blur(radius: r * 0.28))
                for i in 0..<5 {
                    let k = Double(i), a = t * speed * (i.isMultiple(of: 2) ? 1 : -0.7) + k * 1.9
                    let reach = r * (0.34 + 0.16 * sin(t * speed * 0.6 + k) + level * 0.22)
                    let blob = r * (0.62 + 0.18 * sin(t * 0.9 + k * 2.1) + level * 0.3)
                    let c = CGPoint(x: r + cos(a) * reach, y: r + sin(a * 1.15) * reach)
                    context.fill(Path(ellipseIn: CGRect(x: c.x - blob / 2, y: c.y - blob / 2, width: blob, height: blob)),
                                 with: .color(colors[i % 3].opacity(i == 2 ? 0.95 : 0.8)))
                }
            }
            .clipShape(Circle())
            .overlay { // The light on the glass.
                Circle().fill(RadialGradient(colors: [.white.opacity(0.55), .clear], center: UnitPoint(x: 0.32, y: 0.22),
                                             startRadius: 0, endRadius: size * 0.42))
            }
            .overlay { Circle().strokeBorder(.white.opacity(0.28), lineWidth: 0.8) }
            .overlay {
                if mood == .muted { Image(systemName: "mic.slash.fill").font(.system(size: size * 0.34)).foregroundStyle(.white.opacity(0.9)) }
            }
            .frame(width: size, height: size)
            .scaleEffect(1 + breath + level * 0.16)
            .shadow(color: colors[0].opacity(mood == .muted ? 0 : 0.45 + level * 0.4), radius: 7 + level * 10)
        }
        .animation(.spring(duration: 0.25), value: level)
        .accessibilityLabel(mood == .muted ? "Otag dinlemiyor" : "Otag")
    }
}
