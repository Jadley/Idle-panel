import AppKit

let output = URL(fileURLWithPath: CommandLine.arguments[1])
let canvas = NSSize(width: 1024, height: 1024)
let image = NSImage(size: canvas, flipped: false) { _ in
    func rounded(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat,
                 _ radius: CGFloat, _ color: UInt32) {
        NSColor(
            calibratedRed: CGFloat((color >> 16) & 255) / 255,
            green: CGFloat((color >> 8) & 255) / 255,
            blue: CGFloat(color & 255) / 255, alpha: 1
        ).setFill()
        NSBezierPath(roundedRect: NSRect(x: x, y: y, width: w, height: h),
                     xRadius: radius, yRadius: radius).fill()
    }

    rounded(86, 80, 852, 852, 194, 0x101019)
    rounded(86, 96, 852, 840, 194, 0x26213A)
    rounded(210, 300, 282, 420, 58, 0x59447A)
    rounded(532, 300, 282, 420, 58, 0x335765)
    rounded(232, 322, 238, 312, 38, 0x1B1727)
    rounded(554, 322, 238, 312, 38, 0x17252D)
    rounded(258, 656, 36, 36, 18, 0xDCC4FF)
    rounded(580, 656, 36, 36, 18, 0xADE9DE)
    rounded(311, 664, 99, 20, 10, 0xBEA3DF)
    rounded(633, 664, 99, 20, 10, 0x8FCBC2)
    rounded(285, 419, 132, 118, 31, 0x9571C6)
    rounded(607, 419, 132, 118, 31, 0x66B8A7)
    return true
}

guard let tiff = image.tiffRepresentation,
      let bitmap = NSBitmapImageRep(data: tiff),
      let png = bitmap.representation(using: .png, properties: [:]) else {
    fatalError("Não foi possível gerar o ícone.")
}
// An ic10 entry stores a 1024×1024 PNG in the macOS icon container.
func bigEndian(_ count: Int) -> Data {
    withUnsafeBytes(of: UInt32(count).bigEndian) { Data($0) }
}

var icon = Data("icns".utf8)
icon.append(bigEndian(png.count + 16))
icon.append(Data("ic10".utf8))
icon.append(bigEndian(png.count + 8))
icon.append(png)
try icon.write(to: output)
