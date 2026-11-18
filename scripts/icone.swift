import Foundation
import CoreGraphics
import ImageIO
import UniformTypeIdentifiers

// Constrói os dois formatos do sistema a partir do mesmo PNG usado na barra lateral.
let output = URL(fileURLWithPath: CommandLine.arguments[1])
let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
let input = try Data(contentsOf: root.appendingPathComponent("marca/simbolo.png"))
guard let source = CGImageSourceCreateWithData(input as CFData, nil),
      let original = CGImageSourceCreateImageAtIndex(source, 0, nil) else { fatalError("Símbolo inválido") }

func png(_ size: Int) -> Data {
    if size == original.width { return input }
    let space = CGColorSpace(name: CGColorSpace.sRGB)!
    let ctx = CGContext(data: nil, width: size, height: size, bitsPerComponent: 8, bytesPerRow: 0,
                        space: space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    ctx.interpolationQuality = .high
    ctx.draw(original, in: CGRect(x: 0, y: 0, width: size, height: size))
    let data = NSMutableData()
    let dest = CGImageDestinationCreateWithData(data, UTType.png.identifier as CFString, 1, nil)!
    CGImageDestinationAddImage(dest, ctx.makeImage()!, nil)
    precondition(CGImageDestinationFinalize(dest))
    return data as Data
}
func bytes<T: FixedWidthInteger>(_ number: T) -> Data { withUnsafeBytes(of: number) { Data($0) } }
switch output.pathExtension {
case "icns":
    var items = Data()
    for (tag, size) in [("icp4",16), ("icp5",32), ("icp6",64), ("ic07",128), ("ic08",256),
                        ("ic09",512), ("ic10",1024), ("ic11",32), ("ic12",64), ("ic13",256), ("ic14",512)] {
        let data = png(size)
        items += Data(tag.utf8) + bytes(UInt32(data.count + 8).bigEndian) + data
    }
    try (Data("icns".utf8) + bytes(UInt32(items.count + 8).bigEndian) + items).write(to: output)
case "ico":
    let sizes = [16, 24, 32, 48, 64, 128, 256]
    var entries = Data([0, 0, 1, 0]) + bytes(UInt16(sizes.count).littleEndian)
    var payload = Data()
    for size in sizes {
        let data = png(size)
        let dimension = UInt8(truncatingIfNeeded: size) // ICO representa 256 com um byte zero.
        entries += Data([dimension, dimension, 0, 0, 1, 0, 32, 0])
        entries += bytes(UInt32(data.count).littleEndian)
        entries += bytes(UInt32(6 + 16 * sizes.count + payload.count).littleEndian)
        payload += data
    }
    try (entries + payload).write(to: output)
case "png":
    try input.write(to: output)
default:
    fatalError("Use um destino .ico, .icns ou .png")
}
