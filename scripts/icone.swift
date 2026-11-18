import AppKit

// O mesmo desenho produz o símbolo da interface e os ícones do aplicativo.
let destination = URL(fileURLWithPath: CommandLine.arguments[1])
let size = 1024
let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size,
                          bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                          colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
NSGraphicsContext.saveGraphicsState()
NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
func color(_ hex: Int) -> NSColor {
    NSColor(srgbRed: CGFloat(hex >> 16) / 255, green: CGFloat((hex >> 8) & 255) / 255,
            blue: CGFloat(hex & 255) / 255, alpha: 1)
}
let tile = NSBezierPath(roundedRect: NSRect(x: 58, y: 58, width: 908, height: 908), xRadius: 204, yRadius: 204)
color(0x1C1A2B).setFill()
tile.fill()
let rim = NSBezierPath(roundedRect: NSRect(x: 65, y: 65, width: 894, height: 894), xRadius: 197, yRadius: 197)
color(0x494458).setStroke()
rim.lineWidth = 8
rim.stroke()
func polygon(_ points: [(Int, Int)], _ hex: Int) {
    let path = NSBezierPath()
    for (index, p) in points.enumerated() {
        let point = NSPoint(x: p.0, y: 1024 - p.1)
        if index == 0 { path.move(to: point) } else { path.line(to: point) }
    }
    path.close()
    color(hex).setFill()
    path.fill()
}
// Dois painéis com a mesma inclinação e recortes nos cantos internos.
polygon([(252,355),(494,355),(467,450),(330,450),(275,645),(390,645),(362,740),(151,740)], 0xB7A6FF)
polygon([(523,284),(868,284),(769,634),(568,634),(595,539),(695,539),(740,379),(599,379),(497,740),(394,740)], 0xD2F36B)
NSGraphicsContext.restoreGraphicsState()
let png = rep.representation(using: .png, properties: [:])!
if destination.pathExtension == "png" {
    try png.write(to: destination)
} else {
    func bigEndian(_ n: Int) -> Data { withUnsafeBytes(of: UInt32(n).bigEndian) { Data($0) } }
    var icon = Data("icns".utf8)
    icon.append(bigEndian(png.count + 16))
    icon.append(Data("ic10".utf8))
    icon.append(bigEndian(png.count + 8))
    icon.append(png)
    try icon.write(to: destination)
}
