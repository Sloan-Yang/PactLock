import AppKit
import CoreImage
import Vision
import ImageIO

enum PairCode {
    static func grouped(_ code: String) -> String {
        stride(from:0,to:code.count,by:4).map { String(code.dropFirst($0).prefix(4)) }.joined(separator:" ")
    }
    static func qr(_ code: String) -> CGImage? {
        guard let filter = CIFilter(name:"CIQRCodeGenerator") else { return nil }
        filter.setValue(("PACTLOCK:2:"+code).bytes,forKey:"inputMessage")
        filter.setValue("M",forKey:"inputCorrectionLevel")
        guard let image = filter.outputImage else { return nil }
        let sized = image.transformed(by:CGAffineTransform(scaleX:12,y:12))
        return CIContext().createCGImage(sized,from:sized.extent)
    }
    static func read(_ file: URL) throws -> String {
        let data = try LocalFiles.read(file,limit:16*1024*1024)
        let options = [kCGImageSourceCreateThumbnailFromImageAlways:true,
                       kCGImageSourceCreateThumbnailWithTransform:true,
                       kCGImageSourceThumbnailMaxPixelSize:2048] as [CFString:Any]
        guard let source = CGImageSourceCreateWithData(data as CFData,nil),
              let picture = CGImageSourceCreateThumbnailAtIndex(source,0,options as CFDictionary) else {
            throw PactError("无法读取图片。请选择包含完整配对码的图片。")
        }
        let request = VNDetectBarcodesRequest()
        request.symbologies = [.qr]
        try VNImageRequestHandler(cgImage:picture,options:[:]).perform([request])
        let codes = Set((request.results ?? []).compactMap { result -> String? in
            guard let raw = result.payloadStringValue, raw.hasPrefix("PACTLOCK:2:") else { return nil }
            return try? DeviceIdentity.parse(code:raw)
        })
        guard codes.count == 1, let result = codes.first else { throw PactError("请使用只有一个 PactLock 配对二维码的图片。") }
        return result
    }
}
