import AppKit

enum DisplayMode: String, CaseIterable {
    case system, light, dark
    var label: String {
        switch self { case .system: "Sistema"; case .light: "Claro"; case .dark: "Escuro" }
    }
    var appearance: NSAppearance? {
        switch self {
        case .system: nil
        case .light: NSAppearance(named: .aqua)
        case .dark: NSAppearance(named: .darkAqua)
        }
    }
}

enum Identity {
    static func color(_ light: Int, _ dark: Int) -> NSColor {
        NSColor(name: nil) { appearance in
            let rgb = appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua ? dark : light
            return NSColor(srgbRed: CGFloat(rgb >> 16) / 255, green: CGFloat((rgb >> 8) & 255) / 255,
                           blue: CGFloat(rgb & 255) / 255, alpha: 1)
        }
    }
    static let rail = color(0xF6F7F3, 0x202026)
    static let surface = color(0xFFFFFF, 0x2A2931)
    static let border = color(0xD8DFD3, 0x48444F)
    static let ink = color(0x20251F, 0xF5F2FB)
    static let muted = color(0x545D51, 0xC4BDCF)
    static let wash = color(0xE8EFDA, 0x373042)
    static let edge = color(0xA8BD83, 0x8976A6)
    static let violet = color(0x5C438F, 0xCEBCFD)
    static let leaf = color(0x43601F, 0xD2ED99)
    static let cyan = color(0x165E7A, 0x8DE4FF)
    static let amber = color(0x8A5210, 0xFFD280)

    static func accent(_ index: Int) -> NSColor {
        switch index % 4 {
        case 0: violet
        case 1: leaf
        case 2: cyan
        default: amber
        }
    }

    static func tint(_ index: Int) -> NSColor {
        switch index % 4 {
        case 0: color(0xF0EAFA, 0x41364F)
        case 1: color(0xEAF1D9, 0x343E30)
        case 2: color(0xE3F4FA, 0x263B47)
        default: color(0xFBF0DE, 0x453827)
        }
    }

    static func badge(_ number: Int) -> NSImage {
        let size = NSSize(width: 31, height: 25)
        let idx = max(0, number - 1)
        return NSImage(size: size, flipped: false) { rect in
            tint(idx).setFill()
            NSBezierPath(roundedRect: rect.insetBy(dx: 0.5, dy: 0.5), xRadius: 6, yRadius: 6).fill()
            let text = String(format: "%02d", number) as NSString
            let attrs: [NSAttributedString.Key: Any] = [.font: NSFont.monospacedDigitSystemFont(ofSize: 12, weight: .bold),
                                                       .foregroundColor: accent(idx)]
            let measured = text.size(withAttributes: attrs)
            text.draw(at: NSPoint(x: floor((rect.width - measured.width)/2),
                                  y: floor((rect.height - measured.height)/2)), withAttributes: attrs)
            return true
        }
    }
}

final class PanelSurface: NSView {
    var fill = Identity.rail
    override func draw(_ dirtyRect: NSRect) { fill.setFill(); dirtyRect.fill() }
}

final class HeaderSurface: NSView {
    override func draw(_ dirtyRect: NSRect) {
        NSGradient(starting: Identity.surface, ending: Identity.wash)?.draw(in: bounds, angle: 0)
        let top = NSRect(x: 0, y: bounds.maxY - 1, width: bounds.width, height: 1)
        NSGradient(starting: Identity.edge, ending: Identity.border)?.draw(in: top, angle: 0)
    }
}

final class ConnectionBadge: NSStackView {
    var tone: NSColor = Identity.muted { didSet { needsDisplay = true } }
    override func draw(_ dirtyRect: NSRect) {
        let pill = NSBezierPath(roundedRect: bounds.insetBy(dx: 0.5, dy: 0.5), xRadius: 11, yRadius: 11)
        tone.withAlphaComponent(0.10).setFill()
        pill.fill()
        tone.withAlphaComponent(0.30).setStroke()
        pill.stroke()
    }
}
