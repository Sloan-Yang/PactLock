import Foundation

extension PactClient {
    private func beginPairChange() throws {
        try require(vault != nil, "请先允许访问系统钥匙串。")
        try require(!pairing, "正在更新配对信息。")
        pairing = true
        generation += 1
    }
    func invite() async throws {
        try beginPairChange()
        defer { pairing = false }
        try require(box.intent == nil, "请先结束上一次配对。")
        let code = DeviceIdentity.generateCode()
        let digest = DeviceIdentity.digest(code:code)
        let expires = try await api.invite(digest)
        try change { $0.intent = PairIntent(digest:digest,code:code,owner:true,expires:expires) }
    }
    func claim(_ input: String) async throws {
        try beginPairChange()
        defer { pairing = false }
        try require(box.intent == nil, "请先结束上一次配对。")
        let digest = try DeviceIdentity.digest(code:DeviceIdentity.parse(code:input))
        // Retain the invitation across a lost HTTP response. Only a matching
        // binding, verified and explicitly confirmed by both sides, can activate.
        try change { $0.intent = PairIntent(digest:digest,owner:false,expires:now()+300) }
        do { try await api.claim(digest) }
        catch let error as APIError {
            if ["invite_unavailable","already_linked","device_limit","rate_limited"].contains(error.code) {
                try change { $0.intent = nil }
            }
            throw error
        }
    }
    func cancelPairing() async throws {
        try beginPairChange()
        defer { pairing = false }
        if let intent = box.intent {
            try await api.cancel(intent.digest)
            try change {
                if let pending = $0.pending { $0.remove(pending.id) }
                $0.intent = nil
                $0.pending = nil
            }
        }
    }
    func confirm(_ id: String, alias: String) async throws {
        try beginPairChange()
        defer { pairing = false }
        guard var peer = box.pending, peer.id == id, !peer.confirmed,
              peer.link.deadline > now(), peer.link.invitation == box.intent?.digest else {
            throw PactError("配对已变化，请重新核对。")
        }
        peer.rename(alias)
        try change { $0.contacts[id] = peer }
        try await api.confirm(peer.link)
    }
    func unlink(_ id: String) async throws {
        try beginPairChange()
        defer { pairing = false }
        let contact = try box.contact(id)
        let owned = try records.list().items.contains { $0.keeper == contact.peer && !$0.phase.cancellable }
        let held = box.managed.values.contains { $0.link == id && [.locked,.queued,.sent].contains($0.phase) }
        try require(!owned && !held, "这台设备仍有生效中的委托，请先完成解锁。")
        try await api.unlink(id)
        try change { $0.remove(id) }
    }
    func rename(_ id: String, alias: String) throws {
        _ = try box.contact(id)
        try change {
            $0.contacts[id]?.rename(alias)
            let name = $0.contacts[id]?.alias
            for key in $0.managed.keys where $0.managed[key]?.link == id {
                if let name { $0.managed[key]?.alias = name }
            }
        }
    }

    // Only committed desktop records may publish state. The .done marker
    // outlives crashes until the encrypted outbox is safely on disk.
    private func reconcile(_ notices: inout [String]) throws {
        let local = try records.list()
        let current = Set(local.items.map(\.id))
        for item in local.items where item.keeper != nil && item.exportFile == nil {
            if item.phase == .permitted || item.phase == .unlocking {
                do {
                    _ = try records.apply(item.id,release:true)
                    notices.append("「\(item.label)」已解锁")
                } catch {
                    notices.append("「\(item.label)」已获许可，请在本机继续解锁。")
                }
            }
        }
        let completed = try records.completed()
        var finished = [String]()
        try change { state in
            if local.invalid == 0 {
                for sent in state.sent.values {
                    guard let request = sent.request, !request.trial, !current.contains(request.id) else { continue }
                    state.retireRequests(request.id)
                }
            }
            for item in local.items where item.phase == .locked {
                _ = try state.announce(item,released:false)
            }
            for item in completed where item.keeper != nil {
                if try state.announce(item,released:true) { finished.append(item.id) }
            }
        }
        for id in finished { try records.finish(id) }
    }
    // Never replace a new local edit with a network snapshot taken before await.
    // An ACK is sent only in a later round, after the entire receive is durable.
    func synchronize() async throws -> [String] {
        guard vault != nil && !synchronizing && !pairing else { return [] }
        synchronizing = true
        defer { synchronizing = false }
        var notices = [String]()
        try reconcile(&notices)
        let revision = generation
        let acknowledged = Array(box.ack.prefix(64))
        let batch = try await api.sync(acknowledged)
        guard revision == generation && !pairing else { return notices }
        var next = box
        let oldLinks = Set(next.invites.map(\.id))
        try next.bindings(batch.links)
        next.expire()
        next.ack.removeAll { acknowledged.contains($0) }
        if let added = next.invites.first(where:{ !oldLinks.contains($0.id) }) {
            notices.append("已与「\(added.alias)」配对")
        }
        for row in batch.messages {
            let id = row.packet.id
            guard id.isHex(32) else { continue }
            if next.seen[id] == nil {
                do {
                    if let text = try next.receive(row,using:records) { notices.append(text) }
                } catch {
                    // A write failure may be transient. Do not ACK a valid
                    // answer whose local record still needs to be committed.
                    if error is OwnerWriteError { throw error }
                    notices.append("已忽略一条未通过核验的消息。")
                }
                next.seen[id] = min(max(row.packet.expires,now()+120),now()+30*86400+120)
            }
            if !next.ack.contains(id) { next.ack.append(id) }
        }
        try commit(next)
        try reconcile(&notices)
        // Preserve packet IDs on network failure. A duplicate send can be
        // accepted by the service without creating a second approval.
        let packets = Array(box.queue.prefix(10))
        for packet in packets {
            guard revision == generation && !pairing else { break }
            guard box.queue.contains(where:{ $0.id == packet.id }) else { continue }
            try await api.send(packet)
            try change { $0.markSent(packet.id) }
        }
        return notices
    }
}
