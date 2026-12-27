import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

struct SyncBatch: Decodable {
    let links: [Link]
    let messages: [Delivery]
}
struct APIError: LocalizedError {
    let code:String
    var errorDescription: String? {
        switch code {
        case "code_unavailable", "invite_unavailable": return "配对码无效或已过期，请生成新码。"
        case "link_unavailable", "binding_required": return "设备绑定已失效，请重新配对。"
        case "already_linked": return "这两台设备已经配对或正在等待确认。"
        case "device_limit": return "已达到配对数量上限，请先移除不用的设备。"
        case "clock_skew": return "请检查这台 Mac 的日期与时间设置。"
        case "rate_limited","try_later": return "请求太频繁，请稍后重试。"
        case "mailbox_full": return "朋友的信箱暂时已满。消息已保留，稍后会重试。"
        default: return "暂时无法同步，应用会自动重试。"
        }
    }
}

private final class NoRedirects: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

// The production endpoint is fixed. Socket events only wake the durable inbox.
struct MailAPI: Sendable {
    private struct Registration: Decodable { let id: String }
    private struct Invitation: Decodable { let expires: Int }
    private struct Ticket: Decodable { let ticket: String }
    private struct OK: Decodable { let ok: Bool }
    private struct Claim: Decodable { let link: String }
    private struct Failure: Decodable { let detail: String }
    private let identity: DeviceIdentity
    private let session: URLSession
    #if PACT_TEST
    private let origin = "http://127.0.0.1:18761"
    private let events = "ws://127.0.0.1:18761/v2/events"
    #else
    private let origin = "https://api.sloan-yang.com"
    private let events = "wss://api.sloan-yang.com/v2/events"
    #endif

    init(_ identity:DeviceIdentity) {
        self.identity = identity
        let config = URLSessionConfiguration.ephemeral
        config.urlCache = nil
        config.httpCookieStorage = nil
        config.urlCredentialStorage = nil
        config.timeoutIntervalForRequest = 14
        config.timeoutIntervalForResource = 30
        session = URLSession(configuration:config,delegate:NoRedirects(),delegateQueue:nil)
    }
    private func post<T:Encodable,R:Decodable>(_ action:String,_ payload:T, _ response:R.Type, retry: Bool = true) async throws -> R {
        let path = "/v2/" + action
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.withoutEscapingSlashes]
        let body = try encoder.encode(payload)
        guard let url = URL(string:origin+path) else { throw PactError("服务地址无效。") }
        var request = URLRequest(url:url)
        request.httpMethod = "POST"
        request.httpBody = body
        request.allHTTPHeaderFields = try identity.headers(path:path,body:body)
        let (data, result) = try await session.data(for:request)
        guard let result = result as? HTTPURLResponse, result.url == url, data.count < 1024*1024,
              result.mimeType == "application/json" else { throw APIError(code:"unexpected") }
        if !(200...299).contains(result.statusCode) {
            let code = (try? JSONDecoder().decode(Failure.self,from:data).detail) ?? "network"
            if code == "not_registered" && retry {
                let info = ["signing":identity.signing,"agreement":identity.agreement]
                let registered = try await post("register",info,Registration.self,retry:false)
                try require(registered.id == identity.id,"服务端设备编号不匹配。")
                return try await post(action,payload,response,retry:false)
            }
            throw APIError(code:code)
        }
        return try JSONDecoder().decode(R.self,from:data)
    }
    func invite(_ digest:String) async throws -> Int {
        try await post("invite",["digest":digest],Invitation.self).expires
    }
    func claim(_ digest:String) async throws {
        let result = try await post("claim",["digest":digest],Claim.self)
        try require(result.link.isHex(32))
    }
    func confirm(_ link:Link) async throws {
        let result = try await post("confirm",["link":link.id, "proof":identity.proof(link)],OK.self)
        try require(result.ok)
    }
    func unlink(_ id:String) async throws {
        let result = try await post("unlink",["link":id],OK.self)
        try require(result.ok)
    }
    func cancel(_ digest:String) async throws {
        let result = try await post("cancel",["digest":digest],OK.self)
        try require(result.ok)
    }
    func usage(version:String, locked:Bool) async throws {
        var fields = ["platform":"macos","version":version]
        if locked { fields["lock"] = UUID().uuidString.replacingOccurrences(of:"-",with:"").lowercased() }
        _ = try await post("usage",fields,OK.self,retry:false)
    }
    func sync(_ ack:[String]) async throws -> SyncBatch {
        let batch = try await post("sync",["ack":ack],SyncBatch.self)
        try require(batch.links.count <= 32 && batch.messages.count <= 32)
        return batch
    }
    func send(_ packet:Envelope) async throws {
        let result = try await post("send",packet,Registration.self)
        try require(result.id == packet.id, "消息投递未确认。")
    }
    func listen(onEvent:@escaping @Sendable (Bool) async -> Void) async throws {
        let value = try await post("ticket",[String:String](),Ticket.self).ticket
        _ = try Data(encoded:value,size:32,url:true)
        guard let url = URL(string:events) else { throw PactError("连接地址无效。") }
        let socket = session.webSocketTask(with:url)
        socket.maximumMessageSize = 2048
        socket.resume()
        try await withTaskCancellationHandler(operation:{
            defer { socket.cancel(with:.goingAway,reason:nil) }
            try await socket.send(.string(value))
            while !Task.isCancelled {
                let event = try await socket.receive()
                guard case let .string(text) = event,
                      let kind = (try? JSONDecoder().decode([String:String].self, from:text.bytes))?["event"] else { continue }
                if kind == "ready" || kind == "sync" { await onEvent(kind == "ready") }
            }
        }, onCancel:{ socket.cancel(with:.goingAway,reason:nil) })
    }
}
