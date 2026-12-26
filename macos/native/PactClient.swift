import Foundation

// Give SwiftUI only display data. Private keys and queued permits stay in the actor.
struct HeldItem: Identifiable {
    let id, delegation, alias, label: String
    let phase: Handover
    let hasKey, protected, hasRecovery, needsWindows: Bool
    init(_ entry: Custody, alias: String?) {
        id = entry.slot
        delegation = entry.id
        self.alias = alias ?? entry.alias
        label = entry.label
        phase = entry.phase
        hasKey = entry.key != nil
        protected = entry.policy != nil
        hasRecovery = entry.recovery != nil
        needsWindows = entry.needsWindows
    }
}

struct Overview {
    var device = ""
    var records = [MacRecord]()
    var invalid = 0
    var contacts = [Contact]()
    var intent: PairIntent?
    var candidate: Contact?
    var trial: Trial?
    var held = [HeldItem]()
    var incoming = [RequestItem]()
    var outgoing = [String:RequestItem]()
    var denied = [String:String]()
    var queued = Set<String>()
    var workPending = false
    func contact(_ id: String) -> Contact? { contacts.first { $0.id == id } }
    func assigned(_ record: MacRecord) -> Contact? { contacts.first { $0.peer == record.keeper } }
    func held(for item: RequestItem) -> HeldItem? {
        guard let friend = contact(item.link), let request = item.request else { return nil }
        return held.first { $0.id == friend.peer + "/" + request.id }
    }
}

actor PactClient {
    nonisolated let api: MailAPI
    let records: Records
    let vault: EncryptedVault?
    private(set) var box: Mailbox
    var synchronizing = false
    var pairing = false
    var generation = 0

    init(root: URL, vault: EncryptedVault?) throws {
        records = try Records(root:root)
        self.vault = vault
        if let existing = try vault?.load(Mailbox.self) {
            try existing.identity.validate()
            box = existing
        } else {
            box = Mailbox()
            try vault?.save(box)
        }
        api = MailAPI(box.identity)
    }

    func commit(_ next: Mailbox) throws {
        if box == next { return }
        guard let vault else { throw PactError("请先允许访问系统钥匙串。") }
        try vault.save(next)
        box = next
    }
    func change(_ update: (inout Mailbox) throws -> Void) throws {
        var next = box
        try update(&next)
        try commit(next)
    }
    func overview() throws -> Overview {
        let list = try records.list()
        var view = Overview()
        view.device = vault == nil ? "" : box.identity.id
        view.records = list.items
        view.invalid = list.invalid
        view.contacts = box.invites
        view.intent = box.intent
        view.candidate = box.pending
        view.trial = box.trial
        view.held = box.managed.values.filter { $0.phase != .test }
            .map { HeldItem($0,alias:box.contacts[$0.link]?.alias) }
            .sorted { ($0.phase == .released ? 1 : 0, $0.alias, $0.label, $0.id) <
                      ($1.phase == .released ? 1 : 0, $1.alias, $1.label, $1.id) }
        view.incoming = box.requests.values.sorted { $0.expires < $1.expires }
        for item in box.sent.values {
            if let id = item.request?.id { view.outgoing[id] = item }
        }
        view.denied = box.denied
        view.queued = Set(box.queue.map(\.id))
        view.workPending = !box.queue.isEmpty || !box.ack.isEmpty
        return view
    }

    func select(_ app: URL) throws -> String { try records.select(app).id }
    func cancel(_ id: String) throws {
        try records.cancel(id)
        try change { $0.retireRequests(id) }
    }
    func startOver(_ id: String, exportTo: URL? = nil) throws -> String {
        let fresh = try records.startOver(id,exportTo:exportTo)
        try change { $0.retireRequests(id) }
        return fresh.id
    }
    func exportKey(_ id: String, to path: URL) throws {
        try require(!box.sent.values.contains { $0.request?.id == id }, "请先停止等待朋友回执。")
        try records.exportKey(id,to:path)
    }
    func send(_ id: String, to link: String) throws {
        let item = try records.read(id)
        let contact = try box.contact(link)
        try require(item.phase == .draft || item.phase == .locked, "当前无需申请。")
        try require(item.keeper == nil || item.keeper == contact.peer, "请联系原保管设备。")
        try change { try $0.send(item.request(item.phase == .locked),to:contact) }
    }
    func stopWaiting(_ id: String) throws {
        try change { $0.retireRequests(id) }
    }
    func importFile(_ id: String, file: URL) throws {
        let current = try records.read(id)
        let release = current.phase == .locked || current.phase == .locking
        try require((current.phase == .offline || release) &&
            file.pathExtension.lowercased() == (release ? "release" : "receipt"), "请选择本次委托的回执或解锁许可。")
        try records.receive(id,raw:LocalFiles.text(file))
        try apply(id,release:release)
    }
    func apply(_ id: String, release: Bool) throws {
        let result = try records.apply(id,release:release)
        guard vault != nil else { return }
        try change { state in
            state.retireRequests(id)
            _ = try state.announce(result,released:release)
        }
        if release && box.announced[id]?.released == true { try records.finish(id) }
    }

    func respond(_ ref: String, approve: Bool, imported: URL? = nil) throws {
        let key = try imported.map { try LocalFiles.text($0) }
        try change { try $0.respond(ref,approve:approve,imported:key) }
    }
    func give(_ slot: String) throws { try change { try $0.give(slot) } }
    func attach(_ slot: String, file: URL, recovery: Bool) throws {
        guard let item = box.managed[slot] else { throw PactError("没有找到这份委托。") }
        let request = try PactRequest(item.raw)
        if recovery {
            let value = try LocalFiles.text(file,limit:524288)
            let pin = try item.policy ?? request.recoveryBinding(value)
            _ = try request.checkRecovery(value,policy:pin)
            try change {
                $0.managed[slot]?.policy = pin
                $0.managed[slot]?.recovery = value
                $0.managed[slot]?.needsWindows = false
            }
        } else {
            let key = try PactKey(LocalFiles.text(file))
            try require(try key.unlock.raw == item.raw, "请选择原保管密钥。")
            try change { $0.managed[slot]?.key = key.raw }
        }
    }
    func backup(_ slot: String, to file: URL, recovery: Bool) throws {
        guard let entry = box.managed[slot], let raw = recovery ? entry.recovery : entry.key else {
            throw PactError("本机未保存这份文件。")
        }
        try LocalFiles.export(raw,to:file,ext:recovery ? "plrestore" : "pkey")
    }

    func startTest(_ link: String) throws {
        let c = try box.contact(link)
        let req = try PactRequest(id:Data.random(28).hex,label:PactRequest.trialName)
        try change {
            if let existing = $0.trial { $0.retireRequests(existing.id) }
            $0.trial = Trial(id:req.id,peer:c.peer)
            try $0.send(req,to:c)
        }
    }
    func testRelease() throws {
        guard let test = box.trial, let pub = test.pub, !test.passed,
              let c = box.invites.first(where:{ $0.peer == test.peer }) else { throw PactError("请重新开始配对测试。") }
        let req = try PactRequest(id:test.id,label:PactRequest.trialName,pub:pub)
        try change { try $0.send(req,to:c) }
    }
    func endTest() throws {
        try change {
            if let old = $0.trial { $0.retireRequests(old.id) }
            $0.trial = nil
        }
    }
}
