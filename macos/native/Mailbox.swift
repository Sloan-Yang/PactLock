import Foundation

struct PairIntent: Codable, Equatable {
    let digest: String
    var code: String?
    let owner: Bool
    var expires: Int
}
struct RequestItem: Codable, Identifiable, Equatable {
    let id, link, raw: String
    let expires: Int
    var request: PactRequest? { try? PactRequest(raw) }
}
struct Trial: Codable, Equatable {
    let id, peer: String
    var pub: String?
    var passed = false
}
enum Handover: String, Codable {
    case waiting, test, locked, queued, sent, released, revoked
    var title:String {
        switch self {
        case .waiting: return "等待朋友锁定"
        case .test: return "配对测试"
        case .locked: return "对方已锁定"
        case .queued: return "等待发送许可"
        case .sent: return "已发送许可"
        case .released: return "对方已解锁"
        case .revoked: return "已解除配对"
        }
    }
}
struct Custody: Codable, Identifiable, Equatable {
    let id, peer, raw: String
    var link, alias: String
    var phase: Handover
    var key, policy, recovery: String?
    var needsWindows = false
    var policySerial = 0
    var recoverySerial = 0
    var queued = [String]()
    var label: String { (try? PactRequest(raw).label) ?? "应用" }
    var slot: String { peer + "/" + id }
}
struct Announcement: Codable, Equatable {
    let link, raw, packet: String
    let expires: Int
    let released: Bool
}

struct Mailbox: Codable, Equatable {
    var identity = DeviceIdentity()
    var contacts = [String:Contact]()
    var intent: PairIntent?
    var pending: Contact?
    var trial: Trial?
    var requests = [String:RequestItem]()
    var sent = [String:RequestItem]()
    var denied = [String:String]()
    var managed = [String:Custody]()
    var announced = [String:Announcement]()
    var seen = [String:Int]()
    var ack = [String]()
    var queue = [Envelope]()
    var invites: [Contact] { contacts.values.filter(\.link.active).sorted { $0.alias < $1.alias } }

    func contact(_ link: String) throws -> Contact {
        guard let c = contacts[link], c.link.active else { throw PactError("请先完成朋友配对。") }
        return c
    }
    mutating func remove(_ link:String) {
        contacts.removeValue(forKey:link)
        sent = sent.filter { $0.value.link != link }
        requests = requests.filter { $0.value.link != link }
        queue.removeAll { $0.link == link }
        announced = announced.filter { $0.value.link != link }
        for (slot,item) in managed where item.link == link && item.phase != .released { managed[slot]?.phase = .revoked }
        if pending?.id == link { pending = nil; intent = nil }
    }
    mutating func bindings(_ links: [Link]) throws {
        var known = Set<String>()
        var candidate: Contact?
        for link in links {
            let pin = contacts[link.id]
            let match = intent?.digest == link.invitation && intent?.owner == (link.owner == identity.id)
            guard pin != nil || match else { continue }
            var checked = try identity.inspect(link)
            if let pin {
                try require(pin.peer == checked.peer && pin.link.owner == link.owner && pin.link.invitation == link.invitation,
                            "朋友设备身份已改变，请重新核对。")
                checked.alias = pin.alias
            }
            if link.active {
                guard pin != nil else { continue }
                contacts[link.id] = checked
                if match { intent = nil }
            } else if match && link.deadline > now() {
                guard (!checked.confirmed || pin != nil) && pin?.link.active != true else { continue }
                candidate = checked
                intent?.code = nil
                intent?.expires = link.deadline
            } else { continue }
            known.insert(link.id)
        }
        for id in Set(contacts.keys).subtracting(known) { remove(id) }
        if candidate == nil && pending != nil && intent?.digest == pending?.link.invitation { intent = nil }
        if let expires = intent?.expires, expires <= now() { intent = nil }
        pending = candidate
    }
    mutating func retireRequests(_ id: String) {
        let stale = Set(sent.values.filter { $0.request?.id == id }.map(\.id))
        queue.removeAll { stale.contains($0.id) }
        for ref in stale { sent.removeValue(forKey:ref) }
        denied.removeValue(forKey:id)
    }
    mutating func send(_ request: PactRequest, to contact: Contact) throws {
        try require(!sent.values.contains { $0.raw == request.raw && $0.expires > now() }, "已经发过申请，请等待朋友确认。")
        let item = try identity.seal(Message(type:"request",raw:request.raw),to:contact)
        queue.append(item)
        sent[item.id] = RequestItem(id:item.id,link:contact.id,raw:request.raw,expires:item.expires)
        denied.removeValue(forKey:request.id)
    }
    mutating func announce(_ record:MacRecord, released:Bool) throws -> Bool {
        guard record.exportFile == nil, let peer = record.keeper else { return false }
        guard let contact = invites.first(where: { $0.peer == peer }) else { return false }
        let request = try record.request(true)
        if let old = announced[record.id] {
            if old.released || (!released && old.link == contact.id && old.expires > now()+86400) { return true }
            queue.removeAll { $0.id == old.packet }
        }
        let packet = try identity.seal(Message(type:released ? "released" : "locked",raw:request.raw),to:contact)
        announced[record.id] = Announcement(link:contact.id,raw:request.raw,packet:packet.id,expires:packet.expires,released:released)
        queue.append(packet)
        if released { retireRequests(record.id) }
        return true
    }
    // Persist the new key and the receipt packet together. The sender never
    // transmits a queued receipt until the encrypted file passes readback.
    mutating func respond(_ ref:String, approve:Bool, imported: String? = nil) throws {
        guard let item = requests[ref], let req = item.request, item.expires > now() else {
            throw PactError("申请已过期，请朋友重新发起。")
        }
        let c = try contact(item.link)
        let slot = c.peer + "/" + req.id
        if !approve {
            queue.append(try identity.seal(Message(type:"deny",ref:ref),to:c))
        } else if req.release {
            if req.label == PactRequest.league && managed[slot]?.policy == nil {
                throw PactError("请先在代管记录中关联签发时保存的 .plrestore 恢复包。")
            }
            if let entry = managed[slot], entry.phase == .locked || entry.phase == .sent || entry.recovery != nil {
                try require(entry.raw == req.raw && entry.link == c.id)
                try give(slot)
            } else {
                let entry = managed[slot]
                if let entry {
                    try require(entry.raw == req.raw && entry.policy == nil && [.test,.waiting].contains(entry.phase) && entry.link == c.id)
                }
                let key = try PactKey(entry?.key ?? imported ?? "")
                let approval = try key.reply(to:req)
                queue.append(try identity.seal(Message(type:"response",raw:approval,ref:ref),to:c))
                if req.trial { managed.removeValue(forKey:slot) }
            }
        } else {
            let key: PactKey
            if let entry = managed[slot] {
                try require([.waiting,.test].contains(entry.phase) && entry.link == c.id)
                key = try PactKey(entry.key ?? "")
                try require(key.request == req, "不匹配的重复申请。")
            } else {
                key = try PactKey(for:req)
                managed[slot] = Custody(id:req.id,peer:c.peer,raw:try key.unlock.raw,link:c.id,alias:c.alias,
                                        phase:req.trial ? .test : .waiting,key:key.raw)
            }
            let paired = try key.reply(to:req)
            queue.append(try identity.seal(Message(type:"response",raw:paired,ref:ref),to:c))
        }
        requests.removeValue(forKey:ref)
    }
    mutating func give(_ slot:String, priorRelease:String? = nil) throws {
        guard var saved = managed[slot], [.locked,.sent].contains(saved.phase) || (saved.phase == .waiting && saved.recovery != nil) else {
            throw PactError("请等朋友完成锁定后再同意解锁。")
        }
        let c = try contact(saved.link)
        try require(c.peer == saved.peer)
        let req = try PactRequest(saved.raw)
        let raw: String
        if let priorRelease { raw = priorRelease }
        else { raw = try PactKey(saved.key ?? "").reply(to:req) }
        try req.verify(raw)
        var packets = [Envelope]()
        try require(saved.policy != nil || req.label != PactRequest.league, "请先关联本次委托的 .plrestore。")
        if let policy = saved.policy {
            guard let recovery = saved.recovery else { throw PactError("请先关联本次委托的 .plrestore。") }
            let digest = try req.checkRecovery(recovery,policy:policy)
            let bytes = recovery.bytes
            let count = (bytes.count+4799)/4800
            for index in 0..<count {
                let text = String(decoding:bytes.dropFirst(4800*index).prefix(4800),as:UTF8.self)
                let part = Message(type:"recovery",raw:raw,text:text,part:index,count:count,digest:digest)
                packets.append(try identity.seal(part,to:c))
            }
        } else {
            packets.append(try identity.seal(Message(type:"grant",raw:raw),to:c))
        }
        queue.removeAll { saved.queued.contains($0.id) }
        saved.queued = packets.map(\.id)
        saved.phase = .queued
        managed[slot] = saved
        requests = requests.filter { !($0.value.link == c.id && $0.value.raw == req.raw) }
        queue += packets
    }
    mutating func markSent(_ id:String) {
        queue.removeAll { $0.id == id }
        for (slot,item) in managed where item.phase == .queued && item.queued.contains(id) {
            managed[slot]?.queued.removeAll { $0 == id }
            if managed[slot]?.queued.isEmpty == true { managed[slot]?.phase = .sent }
        }
    }
    mutating func expire() {
        let time = now()
        seen = seen.filter { $0.value > time }
        sent = sent.filter { $0.value.expires > time }
        requests = requests.filter { $0.value.expires > time }
        let expired = Set(queue.filter { $0.expires <= time }.map(\.id))
        for (slot,item) in managed where item.phase == .queued && !expired.isDisjoint(with:item.queued) {
            managed[slot]?.phase = .locked
            queue.removeAll { item.queued.contains($0.id) }
        }
        queue.removeAll { $0.expires <= time }
        announced = announced.filter { !$0.value.released || $0.value.expires > time }
    }
}
