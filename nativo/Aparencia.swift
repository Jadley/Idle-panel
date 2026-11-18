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
    static let rail = color(0xF5F3EE, 0x1C1A2B)
    static let surface = color(0xFFFEFA, 0x292638)
    static let border = color(0xD9D5D0, 0x464153)
    static let ink = color(0x211E30, 0xF3F0FA)
    static let muted = color(0x625D70, 0xBCB4CB)
    static let violet = color(0x554293, 0xB7A6FF)
    static let leaf = color(0x476110, 0xD2F36B)

    static func badge(_ number: Int) -> NSImage {
        let size = NSSize(width: 31, height: 25)
        return NSImage(size: size, flipped: false) { rect in
            let violetSide = number == 1
            (violetSide ? color(0xE8E2FA, 0x403451) : color(0xE6EDCE, 0x35402C)).setFill()
            NSBezierPath(roundedRect: rect.insetBy(dx: 0.5, dy: 0.5), xRadius: 6, yRadius: 6).fill()
            let text = String(format: "%02d", number) as NSString
            let attrs: [NSAttributedString.Key: Any] = [.font: NSFont.monospacedDigitSystemFont(ofSize: 12, weight: .bold),
                                                       .foregroundColor: violetSide ? violet : leaf]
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

final class SessionButton: NSButton {
    private let number: Int
    init(name: String, number: Int, target: AnyObject, action: Selector) {
        self.number = number
        super.init(frame: .zero)
        title = name
        self.target = target
        self.action = action
        isBordered = false
        setButtonType(.momentaryPushIn)
        setAccessibilityLabel("Configurar " + name)
        heightAnchor.constraint(equalToConstant: 40).isActive = true
    }
    @available(*, unavailable) required init?(coder: NSCoder) { fatalError() }
    override func draw(_ dirtyRect: NSRect) {
        let box = NSBezierPath(roundedRect: bounds.insetBy(dx: 0.5, dy: 0.5), xRadius: 8, yRadius: 8)
        (isHighlighted ? Identity.border : Identity.surface).setFill()
        box.fill()
        Identity.border.setStroke()
        box.stroke()
        Identity.badge(number).draw(in: NSRect(x: 8, y: (bounds.height - 25)/2, width: 31, height: 25),
                                    from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
        let style = NSMutableParagraphStyle()
        style.lineBreakMode = .byTruncatingTail
        let attrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 13, weight: .semibold),
                                                    .foregroundColor: Identity.ink, .paragraphStyle: style]
        let text = title as NSString
        let h = ceil(text.size(withAttributes: attrs).height)
        text.draw(in: NSRect(x: 47, y: (bounds.height - h)/2, width: max(1,bounds.width - 70), height: h), withAttributes: attrs)
        ("›" as NSString).draw(in: NSRect(x: bounds.maxX-19, y: (bounds.height-20)/2, width: 12, height: 20),
                               withAttributes: [.foregroundColor: Identity.muted, .font: NSFont.systemFont(ofSize: 16)])
    }
}
