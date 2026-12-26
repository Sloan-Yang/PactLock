import Foundation

struct OwnerWriteError: LocalizedError {
    let error: Error
    var errorDescription: String? { error.localizedDescription }
}

extension Mailbox {
    mutating func receive(_ row:Delivery, using records:Records) throws -> String? {
        let c = try contact(row.packet.link)
        let item = try identity.open(row,from:c)
        let raw = item.raw ?? ""
        let link = c.id
        let id = row.packet.id
        switch item.type {
        case "request":
            let request = try PactRequest(raw)
            let known = managed[c.peer + "/" + request.id]
            if let known {
                guard known.phase != .released && known.phase != .queued &&
                      (!request.release || request.raw == known.raw) else { return nil }
            }
            requests[id] = RequestItem(id:id,link:link,raw:raw,expires:row.packet.expires)
            return c.alias + (request.release ? "申请解锁「" : "邀请你保管「") + request.label + "」"
        case "response","deny":
            guard let ref = item.ref, let outgoing = sent[ref], outgoing.link == link,
                  outgoing.expires > now(), let req = outgoing.request else { return nil }
            if item.type == "deny" {
                denied[req.id] = c.alias
                sent.removeValue(forKey:ref)
                return "\(c.alias) 拒绝了申请"
            }
            let pub = try req.verify(raw)
            if req.trial {
                guard trial?.id == req.id, trial?.peer == c.peer else { return nil }
                if req.release { trial?.passed = true }
                else { trial?.pub = pub }
            } else {
                guard try LocalFiles.exists(records.url(req.id)) else { sent.removeValue(forKey:ref); return nil }
                let current = try records.read(req.id)
                if (req.release && current.phase == .locked) || (!req.release && current.phase == .draft) {
                    try require(try current.request(req.release).raw == req.raw)
                    try require(current.keeper == nil || current.keeper == c.peer)
                    do { try records.receive(req.id,raw:raw,peer:c.peer) }
                    catch { throw OwnerWriteError(error:error) }
                }
            }
            sent.removeValue(forKey:ref)
            return req.release ? "收到「\(req.label)」的解锁许可" : "\(c.alias) 已同意保管「\(req.label)」"
        case "locked","released":
            let req = try PactRequest(raw)
            let slot = c.peer + "/" + req.id
            var entry = managed[slot] ?? Custody(id:req.id,peer:c.peer,raw:raw,link:c.id,alias:c.alias,phase:.waiting)
            guard entry.raw == raw && entry.phase != .released else { return nil }
            entry.link = link
            entry.alias = c.alias
            if item.type == "released" {
                queue.removeAll { entry.queued.contains($0.id) }
                requests = requests.filter { !($0.value.link == link && $0.value.raw == raw) }
                entry.phase = .released
                entry.queued = []
            } else {
                guard [.waiting,.revoked].contains(entry.phase) || (entry.policy == nil && item.policy != nil) else { return nil }
                if let previous = entry.policy { try require(previous == item.policy) }
                entry.policy = item.policy
                entry.phase = .locked
            }
            managed[slot] = entry
            return c.alias + (entry.phase == .locked ? "已锁定「" : "已解锁「") + req.label + "」"
        case "grant":
            let target = raw.fields[1]
            guard let proof = announced[target], !proof.released, proof.link == c.id,
                  try LocalFiles.exists(records.url(target)) else { return nil }
            let owner = try records.read(target)
            guard owner.keeper == c.peer, owner.phase == .locked, owner.exportFile == nil else { return nil }
            let request = try owner.request(true)
            try require(request.raw == proof.raw)
            try request.verify(raw)
            do { try records.receive(target,raw:raw,peer:c.peer) }
            catch { throw OwnerWriteError(error:error) }
            return "收到「\(owner.label)」的解锁许可"
        case "wdac-request":
            // This device can hold an existing pair, but must never claim
            // that a Windows policy was issued by macOS.
            let slot = c.peer + "/" + raw.fields[1]
            guard var entry = managed[slot], entry.link == link, entry.key != nil, entry.phase == .waiting,
                  entry.label == PactRequest.league, let serial = item.serial, serial > entry.policySerial else { return nil }
            queue.append(try identity.seal(Message(type:"wdac-status",raw:raw,serial:serial,status:"windows"),to:c))
            entry.policySerial = serial
            entry.needsWindows = true
            managed[slot] = entry
            return "这份英雄联盟防护需要另一台 Windows 签发"
        case "wdac-recovery-request":
            let slot = c.peer + "/" + raw.fields[1]
            guard let entry = managed[slot], entry.link == link, entry.policy == item.policy,
                  entry.recovery != nil, [.sent,.locked].contains(entry.phase),
                  let serial = item.serial, serial > entry.recoverySerial, serial <= now()+120 else { return nil }
            // Only resend a matching, previously issued approval. give
            // verifies its original signature before opening the archive.
            try give(slot,priorRelease:raw)
            managed[slot]?.recoverySerial = serial
            return "已补发授权过的恢复包"
        default: return nil
        }
    }
}
