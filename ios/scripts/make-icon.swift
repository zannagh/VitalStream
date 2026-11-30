#!/usr/bin/env swift
// Redraws the app icon: a pulse line on a solid colour. Run from the repository root:
// swift ios/scripts/make-icon.swift
import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

let side = 1024
let lineWidth: CGFloat = 56

/// The pulse line in pixels, measured from the top left.
let pulse: [CGPoint] = [
    CGPoint(x: 128, y: 532),
    CGPoint(x: 312, y: 532),
    CGPoint(x: 380, y: 420),
    CGPoint(x: 468, y: 744),
    CGPoint(x: 572, y: 260),
    CGPoint(x: 660, y: 612),
    CGPoint(x: 716, y: 532),
    CGPoint(x: 896, y: 532),
]

func srgb(_ hex: UInt32) -> CGColor {
    CGColor(
        srgbRed: CGFloat((hex >> 16) & 0xFF) / 255,
        green: CGFloat((hex >> 8) & 0xFF) / 255,
        blue: CGFloat(hex & 0xFF) / 255,
        alpha: 1)
}

func draw(line: CGColor, background: CGColor) -> CGImage {
    // No alpha channel: App Store Connect rejects a default icon that has one.
    let context = CGContext(
        data: nil, width: side, height: side, bitsPerComponent: 8, bytesPerRow: 0,
        space: CGColorSpace(name: CGColorSpace.sRGB)!,
        bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
    context.setFillColor(background)
    context.fill(CGRect(x: 0, y: 0, width: side, height: side))
    // Core Graphics counts rows from the bottom.
    context.addLines(between: pulse.map { CGPoint(x: $0.x, y: CGFloat(side) - $0.y) })
    context.setStrokeColor(line)
    context.setLineWidth(lineWidth)
    context.setLineCap(.round)
    context.setLineJoin(.round)
    context.strokePath()
    return context.makeImage()!
}

func write(_ image: CGImage, to path: String) {
    let url = URL(fileURLWithPath: path) as CFURL
    let destination = CGImageDestinationCreateWithURL(url, UTType.png.identifier as CFString, 1, nil)!
    CGImageDestinationAddImage(destination, image, nil)
    guard CGImageDestinationFinalize(destination) else {
        fatalError("could not write \(path)")
    }
    print("wrote \(path)")
}

write(
    draw(line: srgb(0x5EEAD4), background: srgb(0x0F2A3F)),
    to: "ios/VitalStream/Assets.xcassets/AppIcon.appiconset/icon-1024.png")
