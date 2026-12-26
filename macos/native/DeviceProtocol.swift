import Foundation
#if canImport(CryptoKit)
import CryptoKit
#else
import Crypto
#endif

struct Link: Codable, Equatable {
    let id, owner, guest, invitation, signing, agreement: String
    var owner_proof, guest_proof: String?
    var active: Bool
    let deadline: Int
    func binding(_ device: String) -> Data {
        lines("PactLock/v2/bind",id,owner,guest,invitation,device)
    }
}

struct Contact: Identifiable, Codable, Equatable {
    var link: Link
    let peer: String
    var alias: String
    var id: String { link.id }
    var confirmed: Bool { link.owner == peer ? link.guest_proof != nil : link.owner_proof != nil }
    var fingerprint: String {
        let value = lines("PactLock/v2/pair", id, link.owner, link.guest, link.invitation).digest
        return stride(from: 0, to: 16, by: 4).map { String(value.dropFirst($0).prefix(4)).uppercased() }.joined(separator: " ")
    }
    mutating func rename(_ name: String) {
        let safe = name.unicodeScalars.filter { ![.control,.format].contains($0.properties.generalCategory) }
        let value = String(String(safe).trimmingCharacters(in: .whitespacesAndNewlines).prefix(32))
        alias = value.isEmpty ? "设备 " + peer.short : value
    }
}

struct Message: Codable, Equatable {
    let type: String
    var raw: String?
    var ref: String?
    var policy: String?
    var serial: Int?
    var status: String?
    var text: String?
    var part, count: Int?
    var digest: String?

    func validate() throws {
        let raw = self.raw ?? ""
        try require(!raw.contains("Pact1-key") && !(text ?? "").contains("Pact1-key"), "私钥只能保存在本机。")
        var keys = Set(["type", "raw"])
        switch type {
        case "request", "locked", "released":
            let r = try PactRequest(raw)
            if type != "request" { try require(r.release && !r.trial) }
            if let policy {
                try require(type == "locked" && policy.isHex(64, uppercase: true) && r.label == PactRequest.league)
                keys.insert("policy")
            }
        case "grant", "recovery", "wdac-recovery-request":
            let f = raw.fields
            try require(f.count == 3 && f[0] == "Pact1-release" && f[1].lowercased().isHex(56))
            _ = try Data(encoded: f[2],size: 64)
            if type == "recovery" {
                guard let text, let count, let part, let digest else { throw PactError("缺少恢复包分片。") }
                try require(count > 0 && count <= 110 && part >= 0 && part < count && text.utf8.count <= 4800 &&
                    !text.isEmpty && (part == count-1 || text.utf8.count == 4800) && part*4800 + text.utf8.count <= 524288 &&
                    digest.isHex(64, uppercase: true))
                keys.formUnion(["text", "part", "count", "digest"])
            }
            if type == "wdac-recovery-request" {
                try require(policy?.isHex(64, uppercase: true) == true && (serial ?? 0) > 0)
                keys.formUnion(["serial","policy"])
            }
        case "deny", "response":
            try require(ref?.isHex(32) == true)
            keys.insert("ref")
            if type == "deny" { keys.remove("raw") }
            else { try require((raw.hasPrefix("Pact1-paired|") || raw.hasPrefix("Pact1-release|")) && raw.utf8.count <= 1024) }
        case "wdac-request", "wdac-status":
            let f = raw.fields
            try require(f.count == 4 && f[0] == "PactWD2" && f[1].lowercased().isHex(56) &&
                UUID(uuidString: f[2]) != nil && f[3].isHex(64,uppercase: true) &&
                (1...2147483647).contains(serial ?? 0))
            keys.insert("serial")
            if type == "wdac-status" {
                try require(["windows","review","declined","saved"].contains(status ?? ""))
                keys.insert("status")
            }
        default: throw PactError("无法识别消息类型。")
        }
        let object = try JSONSerialization.jsonObject(with: JSONEncoder().encode(self)) as? [String: Any]
        try require(object.map { Set($0.keys) == keys } == true, "消息字段不匹配。")
    }
}

struct Envelope: Codable, Identifiable, Equatable {
    let link, id, to, ephemeral, iv: String
    let expires: Int
    var box = "", signature = ""
    func header(sender: String) -> Data {
        lines("PactLock/v2/seal", link, id, sender, to, ephemeral, iv, String(expires))
    }
}

struct Delivery: Codable {
    let sender: String
    let packet: Envelope
}

struct DeviceIdentity: Codable, Equatable {
    private let signatureKey, agreementKey: Data
    let signing, agreement: String
    var id: String { lines("PactLock/v2/device",signing,agreement).digest }
    init() {
        let s = P256.Signing.PrivateKey()
        let d = P256.KeyAgreement.PrivateKey()
        signatureKey = s.rawRepresentation
        agreementKey = d.rawRepresentation
        signing = s.publicKey.x963Representation.url64
        agreement = d.publicKey.x963Representation.url64
    }
    func validate() throws {
        let s = try P256.Signing.PrivateKey(rawRepresentation: signatureKey)
        let d = try P256.KeyAgreement.PrivateKey(rawRepresentation: agreementKey)
        try require(signing != agreement && s.publicKey.x963Representation.url64 == signing &&
                    d.publicKey.x963Representation.url64 == agreement, "设备密钥与记录不匹配。")
    }
    private func sign(_ bytes: Data) throws -> String {
        try P256.Signing.PrivateKey(rawRepresentation: signatureKey).signature(for: bytes).rawRepresentation.url64
    }
    private func verify(_ encoded: String, _ sig: String, _ bytes: Data) throws {
        let key = try P256.Signing.PublicKey(x963Representation: Data(encoded: encoded,size:65,url:true))
        let signature = try P256.Signing.ECDSASignature(rawRepresentation: Data(encoded:sig,size:64,url:true))
        try require(key.isValidSignature(signature, for: bytes), "设备签名无效。")
    }
    static func generateCode() -> String {
        let alphabet = Array("ABCDEFGHJKLMNPQRSTUVWXYZ23456789")
        return String(Data.random(12).map { alphabet[Int($0 & 31)] })
    }
    static func parse(code: String) throws -> String {
        var value = code.uppercased().filter { !$0.isWhitespace && $0 != "-" }
        if value.hasPrefix("PACTLOCK:2:") { value.removeFirst(11) }
        try require(value.count == 12 && value.allSatisfy { "ABCDEFGHJKLMNPQRSTUVWXYZ23456789".contains($0) },
                    "请输入 12 位配对码，或选择 PactLock 二维码。")
        return value
    }
    static func digest(code: String) -> String { lines("PactLock/v2/code",code).digest }
    func inspect(_ link: Link) throws -> Contact {
        try require(link.id.isHex(32) && link.invitation.isHex(64) && link.owner.isHex(64) &&
                    link.guest.isHex(64) && link.owner != link.guest && [link.owner,link.guest].contains(id))
        let owner = link.owner == id
        let peer = owner ? link.guest : link.owner
        try require(link.signing != link.agreement && lines("PactLock/v2/device",link.signing,link.agreement).digest == peer)
        _ = try P256.Signing.PublicKey(x963Representation: Data(encoded:link.signing,size:65,url:true))
        _ = try P256.KeyAgreement.PublicKey(x963Representation: Data(encoded:link.agreement,size:65,url:true))
        if let proof = link.owner_proof { try verify(owner ? signing : link.signing,proof,link.binding(link.owner)) }
        if let proof = link.guest_proof { try verify(owner ? link.signing : signing,proof,link.binding(link.guest)) }
        try require(link.active == (link.owner_proof != nil && link.guest_proof != nil))
        return Contact(link:link,peer:peer,alias:"设备 " + peer.short)
    }
    func proof(_ link: Link) throws -> String { try sign(link.binding(id)) }
    func headers(path: String, body: Data) throws -> [String:String] {
        let time = String(now()), nonce = Data.random(16).url64
        let signed = try sign(lines("PactLock/v2/http","POST",path,id,time,nonce,body.digest))
        return ["Content-Type":"application/json", "X-Pact-Device":id, "X-Pact-Time":time,
                "X-Pact-Nonce":nonce, "X-Pact-Signature":signed]
    }
    private func derive(_ privateKey: P256.KeyAgreement.PrivateKey, _ publicText: String, _ iv: Data, _ header: Data) throws -> SymmetricKey {
        let pub = try P256.KeyAgreement.PublicKey(x963Representation: Data(encoded:publicText,size:65,url:true))
        let shared = try privateKey.sharedSecretFromKeyAgreement(with:pub)
        return shared.hkdfDerivedSymmetricKey(using:SHA256.self,salt:iv,sharedInfo:header,outputByteCount:32)
    }
    func seal(_ message: Message, to contact: Contact) throws -> Envelope {
        try message.validate()
        try require(contact.link.active && contact.id.isHex(32) && contact.peer.isHex(64))
        let temp = P256.KeyAgreement.PrivateKey(), iv = Data.random(12)
        var p = Envelope(link:contact.id,id:Data.random(16).hex,to:contact.peer,
                         ephemeral:temp.publicKey.x963Representation.url64,iv:iv.url64,expires:now()+7*86400)
        let header = p.header(sender:id)
        let key = try derive(temp,contact.link.agreement,iv,header)
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.withoutEscapingSlashes]
        let box = try AES.GCM.seal(encoder.encode(message),using:key,nonce:AES.GCM.Nonce(data:iv),authenticating:header)
        p.box = (box.ciphertext + box.tag).url64
        try require(p.box.utf8.count <= 8192, "消息过大。")
        p.signature = try sign(header + "\n".bytes + p.box.bytes)
        return p
    }
    func open(_ row: Delivery, from contact: Contact) throws -> Message {
        let p = row.packet
        try require(contact.link.active && contact.peer == row.sender && p.link == contact.id && p.to == id &&
            p.id.isHex(32) && p.expires > now() && p.expires <= now()+30*86400+120 && p.box.utf8.count <= 8192)
        let header = p.header(sender:row.sender)
        try verify(contact.link.signing,p.signature,header + "\n".bytes + p.box.bytes)
        let iv = try Data(encoded:p.iv,size:12,url:true)
        let privateKey = try P256.KeyAgreement.PrivateKey(rawRepresentation:agreementKey)
        let key = try derive(privateKey,p.ephemeral,iv,header)
        let sealed = try AES.GCM.SealedBox(combined:iv + Data(encoded:p.box,url:true))
        let raw = try AES.GCM.open(sealed,using:key,authenticating:header)
        let message = try JSONDecoder().decode(Message.self,from:raw)
        let original = try JSONSerialization.jsonObject(with:raw) as? NSDictionary
        let parsed = try JSONSerialization.jsonObject(with:JSONEncoder().encode(message)) as? NSDictionary
        try require(original != nil && original == parsed)
        try message.validate()
        return message
    }
}
