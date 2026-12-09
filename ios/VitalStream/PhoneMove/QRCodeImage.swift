import CoreImage.CIFilterBuiltins
import SwiftUI

/// A QR code of `text`, drawn sharp at any size. Never selectable; the screen showing it covers itself in the app switcher.
struct QRCodeImage: View {
    let text: String

    var body: some View {
        if let image = Self.image(text) {
            Image(decorative: image, scale: 1)
                .interpolation(.none)
                .resizable()
                .scaledToFit()
        } else {
            Text("The code could not be drawn.")
        }
    }

    private static func image(_ text: String) -> CGImage? {
        let filter = CIFilter.qrCodeGenerator()
        filter.message = Data(text.utf8)
        filter.correctionLevel = "M"
        guard let output = filter.outputImage else {
            return nil
        }
        return CIContext().createCGImage(output, from: output.extent)
    }
}
