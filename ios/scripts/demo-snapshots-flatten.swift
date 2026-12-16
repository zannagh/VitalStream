import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

// Rewrites PNGs in place as sRGB without an alpha channel, as App Store Connect wants them.
// Usage: swift demo-snapshots-flatten.swift <png>...

let srgb = CGColorSpace(name: CGColorSpace.sRGB)!
for path in CommandLine.arguments.dropFirst() {
    let url = URL(fileURLWithPath: path)
    guard let source = CGImageSourceCreateWithURL(url as CFURL, nil), let image = CGImageSourceCreateImageAtIndex(source, 0, nil),
          let context = CGContext(
              data: nil, width: image.width, height: image.height, bitsPerComponent: 8, bytesPerRow: 0, space: srgb,
              bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue),
          let out = { context.draw(image, in: CGRect(x: 0, y: 0, width: image.width, height: image.height)); return context.makeImage() }(),
          let destination = CGImageDestinationCreateWithURL(url as CFURL, UTType.png.identifier as CFString, 1, nil)
    else {
        FileHandle.standardError.write(Data("cannot flatten \(path)\n".utf8))
        exit(1)
    }
    CGImageDestinationAddImage(destination, out, nil)
    guard CGImageDestinationFinalize(destination) else {
        exit(1)
    }
}
