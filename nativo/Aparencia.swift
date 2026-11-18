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
    static let rail = color(0xF5F6F1, 0x202026)
    static let surface = color(0xFEFEFB, 0x2B2B32)
    static let border = color(0xCDD3C6, 0x514B5F)
    static let ink = color(0x211E30, 0xF3F0FA)
    static let muted = color(0x545D51, 0xC4BDCF)
    static let wash = color(0xEAF0DB, 0x373140)
    static let edge = color(0xA8BD83, 0x8976A6)
    static let heading = color(0x536743, 0xCCBBE9)
    static let hover = color(0xE6EFCE, 0x40364F)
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

final class HeaderSurface: NSView {
    override func draw(_ dirtyRect: NSRect) {
        NSGradient(starting: Identity.surface, ending: Identity.wash)?.draw(in: bounds, angle: 0)
        let top = NSRect(x: 0, y: bounds.maxY - 1, width: bounds.width, height: 1)
        NSGradient(starting: Identity.edge, ending: Identity.border)?.draw(in: top, angle: 0)
    }
}

final class BrandPlate: NSView {
    private static func art(_ name: String) -> NSImage? {
        Bundle.main.url(forResource: name, withExtension: "png").flatMap(NSImage.init(contentsOf:))
    }
    private static let light = art("faixa-clara")
    private static let dark = art("faixa-escura")
    override func draw(_ dirtyRect: NSRect) {
        let dark = effectiveAppearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
        let image = dark ? Self.dark : Self.light
        if let image, !NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast {
            image.draw(in: bounds, from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
        } else {
            Identity.surface.setFill()
            NSBezierPath(roundedRect: bounds, xRadius: 10, yRadius: 10).fill()
        }
    }
    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        needsDisplay = true
    }
}

final class SessionButton: NSButton {
    private let number: Int
    private var hoverArea: NSTrackingArea?
    private var hovered = false { didSet { needsDisplay = true } }

    init(name: String, number: Int, target: AnyObject, action: Selector) {
        self.number = number
        super.init(frame: .zero)
        title = name
        self.target = target
        self.action = action
        isBordered = false
        setButtonType(.momentaryPushIn)
        setAccessibilityLabel("Configurar " + name)
        heightAnchor.constraint(equalToConstant: 44).isActive = true
    }
    @available(*, unavailable) required init?(coder: NSCoder) { fatalError() }
    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let hoverArea { removeTrackingArea(hoverArea) }
        let area = NSTrackingArea(rect: .zero, options: [.mouseEnteredAndExited, .activeInKeyWindow, .inVisibleRect],
                                  owner: self, userInfo: nil)
        addTrackingArea(area)
        hoverArea = area
    }
    override func mouseEntered(with event: NSEvent) { hovered = true }
    override func mouseExited(with event: NSEvent) { hovered = false }

    override func draw(_ dirtyRect: NSRect) {
        let rect = bounds.insetBy(dx: 1, dy: 2)
        let box = NSBezierPath(roundedRect: rect, xRadius: 9, yRadius: 9)
        // A borda inferior dá relevo aos cartões e desaparece durante o clique.
        if !isHighlighted {
            Identity.border.withAlphaComponent(0.50).setFill()
            let offset = rect.offsetBy(dx: 0, dy: isFlipped ? 1.5 : -1.5)
            NSBezierPath(roundedRect: offset, xRadius: 9, yRadius: 9).fill()
        }
        let end = isHighlighted ? Identity.border : (hovered ? Identity.hover : Identity.surface)
        NSGradient(starting: hovered ? Identity.wash : Identity.surface, ending: end)?.draw(in: box, angle: 0)
        (hovered || isHighlighted ? Identity.edge : Identity.border).setStroke()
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
