import Foundation
#if canImport(CryptoKit)
import CryptoKit
#else
import Crypto
#endif

struct PactError: LocalizedError {
    let errorDescription: String?
    init(_ text: String) { errorDescription = text }
}

func require(_ valid: Bool, _ message: String = "数据核验未通过。") throws {
    if !valid { throw PactError(message) }
}

extension Data {
    static func random(_ count: Int) -> Data {
        var source = SystemRandomNumberGenerator()
        return Data((0..<count).map { _ in UInt8.random(in: 0...255, using: &source) })
    }
    var hex: String { map { String(format: "%02x", $0) }.joined() }
    var digest: String { Data(SHA256.hash(data: self)).hex }
    var b64: String { base64EncodedString() }
    var url64: String {
        b64.replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
    }
    init(encoded: String, size: Int? = nil, url: Bool = false) throws {
        var padded = encoded
        if url {
            padded = encoded.replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
            padded += String(repeating: "=", count: (4 - padded.count % 4) % 4)
        }
        guard let bytes = Data(base64Encoded: padded), !bytes.isEmpty,
              size == nil || bytes.count == size, (url ? bytes.url64 : bytes.b64) == encoded else {
            throw PactError("数据编码或长度无效。")
        }
        self = bytes
    }
}
extension String {
    var bytes: Data { Data(utf8) }
    var fields: [String] { components(separatedBy: "|") }
    var short: String { String(prefix(8)) }
    func isHex(_ length: Int, uppercase: Bool = false) -> Bool {
        utf8.count == length && utf8.allSatisfy { (48...57).contains($0) || (uppercase ? (65...70) : (97...102)).contains($0) }
    }
    var visibleName: Bool {
        !isEmpty && utf16.count <= 255 && !unicodeScalars.contains {
            [.control, .format].contains($0.properties.generalCategory) || $0 == "/" || $0 == "\\"
        }
    }
}
func now() -> Int { Int(Date().timeIntervalSince1970) }
func lines(_ fields: String...) -> Data { fields.joined(separator: "\n").bytes }

// Pact1 uses Windows CNG ECS1/ECS2 blobs and raw (r,s) ECDSA signatures.
// Only a public request, its receipt, or a release may leave the device.
struct PactRequest: Equatable {
    static let trialName = "PactLock 配对测试"
    static let league = "英雄联盟 · 国服（6 个程序）"
    static let publicHeader = Data([69,67,83,49,32,0,0,0])
    static let privateHeader = Data([69,67,83,50,32,0,0,0])
    let id: String
    let label: String
    let pub: String?
    var release: Bool { pub != nil }
    var trial: Bool { label == Self.trialName }
    var raw: String {
        let base = (release ? "Pact1-unlock|" : "Pact1-request|") + id + "|" + label.bytes.b64
        return pub.map { base + "|" + $0 } ?? base
    }

    init(id: String, label: String, pub: String? = nil) throws {
        try require(id.lowercased().isHex(56) && label.visibleName, "委托编号或程序名称无效。")
        if let pub { _ = try Self.readPublic(pub) }
        self.id = id
        self.label = label
        self.pub = pub
    }
    init(_ text: String) throws {
        let f = text.fields
        try require(text.utf8.count <= 2048 && ((f.count == 3 && f[0] == "Pact1-request") ||
            (f.count == 4 && f[0] == "Pact1-unlock")), "无法识别代管请求。")
        guard let label = String(data: try Data(encoded: f[2]), encoding: .utf8) else { throw PactError("程序名称无效。") }
        try self.init(id: f[1], label: label, pub: f.count == 4 ? f[3] : nil)
        try require(raw == text)
    }
    static func readPublic(_ pub: String) throws -> P256.Signing.PublicKey {
        let blob = try Data(encoded: pub, size: 72)
        try require(blob.prefix(8) == publicHeader, "公钥格式不正确。")
        return try P256.Signing.PublicKey(x963Representation: Data([4]) + blob.dropFirst(8))
    }
    func signedData(publicKey: String) -> Data {
        let purpose = release ? "release" : "receipt"
        return "PactLock/v1/\(purpose)/\(id)|\(label.bytes.b64)|\(publicKey)".bytes
    }
    @discardableResult func verify(_ reply: String) throws -> String {
        let f = reply.fields
        try require(reply.utf8.count <= 1024 && f.count == (release ? 3 : 4) &&
            f[0] == (release ? "Pact1-release" : "Pact1-paired") && f[1] == id,
            "回复与本次委托不匹配。")
        let key = pub ?? f[2]
        let signature = try P256.Signing.ECDSASignature(rawRepresentation: Data(encoded: f[f.count-1], size: 64))
        try require(try Self.readPublic(key).isValidSignature(signature, for: signedData(publicKey: key)),
                    "签名验证失败，请使用原保管人签发的文件。")
        return key
    }
    func recoveryBinding(_ contents: String) throws -> String {
        let lines = contents.components(separatedBy:"\n")
        try require(lines.count == 3 && lines[0] == "PactRestore2", "请选择完整的 .plrestore 恢复包。")
        let f = lines[1].fields
        try require(f.count == 12)
        return (Array(f.prefix(7)) + [f[10]]).joined(separator:"|").bytes.digest.uppercased()
    }
    func checkRecovery(_ contents: String, policy: String) throws -> String {
        guard let pub, label == Self.league, policy.isHex(64, uppercase: true), contents.utf8.count <= 524288 else {
            throw PactError("请选择本次委托的 Windows 恢复包。")
        }
        let key = try Self.readPublic(pub)
        let records = contents.components(separatedBy: "\n")
        try require(records.count == 3 && records[0] == "PactRestore2")
        for (line, purpose) in zip(records.dropFirst(), ["recovery", "lock"]) {
            let f = line.fields
            try require(f.count == 12 && f[0] == "PactWD2" && f[1] == id && f[7] == purpose &&
                UUID(uuidString: f[2]) != nil && [3,4,5,6,10].allSatisfy { f[$0].isHex(64, uppercase: true) })
            try require((Array(f.prefix(7)) + [f[10]]).joined(separator:"|").bytes.digest.uppercased() == policy,
                        "恢复包属于另一份签名策略。")
            let xml = try Data(encoded:f[8])
            let binary = try Data(encoded:f[9])
            try require(xml.count <= 98304 && binary.count <= 196608 && f[5] != f[6] && f[10] != f[3] &&
                binary.digest.uppercased() == f[purpose == "lock" ? 5 : 6], "恢复包文件内容不匹配。")
            let sig = try P256.Signing.ECDSASignature(rawRepresentation: Data(encoded: f[11], size: 64))
            try require(key.isValidSignature(sig, for: f.prefix(11).joined(separator:"|").bytes), "恢复包签名不匹配。")
        }
        return contents.bytes.digest.uppercased()
    }
}

struct PactKey {
    let request: PactRequest
    private let signing: P256.Signing.PrivateKey
    var pub: String { (PactRequest.publicHeader + signing.publicKey.x963Representation.dropFirst()).b64 }
    var raw: String {
        let blob = PactRequest.privateHeader + signing.publicKey.x963Representation.dropFirst() + signing.rawRepresentation
        return ["Pact1-key", request.id, request.label.bytes.b64, pub, blob.b64].joined(separator:"|")
    }
    var unlock: PactRequest { get throws { try PactRequest(id: request.id, label: request.label, pub: pub) } }
    init(for request: PactRequest) throws {
        try require(!request.release, "请使用保管时的原密钥。")
        self.request = request
        signing = P256.Signing.PrivateKey()
    }
    init(_ raw: String) throws {
        let f = raw.fields
        try require(raw.utf8.count <= 8192 && f.count == 5 && f[0] == "Pact1-key", "请选择 PactLock 的 .pkey 文件。")
        request = try PactRequest(["Pact1-request",f[1],f[2]].joined(separator:"|"))
        let blob = try Data(encoded: f[4], size: 104)
        signing = try P256.Signing.PrivateKey(rawRepresentation: blob.suffix(32))
        try require(self.raw == raw, "密钥内容和公钥不一致。")
    }
    func reply(to target: PactRequest, offline: Bool = false) throws -> String {
        try require(target.id == request.id && target.label.bytes == request.label.bytes &&
            (!target.release || target.pub == pub), "请提供本次委托的原密钥。")
        let sig = try signing.signature(for: target.signedData(publicKey: pub)).rawRepresentation.b64
        let paired = target.release ? "Pact1-release|\(target.id)|\(sig)" : "Pact1-paired|\(target.id)|\(pub)|\(sig)"
        try target.verify(paired)
        return offline && !target.release ? "Pact1-receipt|\(target.id)|\(sig)" : paired
    }
}
