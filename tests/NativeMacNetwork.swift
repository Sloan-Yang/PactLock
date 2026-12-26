#if PACT_NETWORK_TEST
import Foundation

#if os(macOS)
private actor Events {
    var events = [Bool]()
    func note(_ ready: Bool) { events.append(ready) }
    func wait(_ value: Bool) async throws {
        for _ in 0..<100 {
            if events.contains(value) { return }
            try await Task.sleep(nanoseconds:100_000_000)
        }
        throw PactError("WebSocket notification timeout")
    }
}
#endif

func testNetwork(root: URL, app: URL) async throws {
    let a = root.appendingPathComponent("owner"), b = root.appendingPathComponent("keeper")
    let ownerVault = try EncryptedVault(directory:a,testKey:Data.random(32))
    let friendVault = try EncryptedVault(directory:b,testKey:Data.random(32))
    let owner = try PactClient(root:a,vault:ownerVault)
    let friend = try PactClient(root:b,vault:friendVault)
    let initial = try await owner.overview()
    try await owner.invite()
    guard let code = try await owner.overview().intent?.code else { throw PactError("No pairing code") }
    #if os(macOS)
    let notifications = Events()
    let watcher = Task { try await owner.api.listen { ready in await notifications.note(ready) } }
    defer { watcher.cancel() }
    try await notifications.wait(true)
    try check(true,"WebSocket receives authenticated ready")
    #endif
    try await friend.claim(code)
    #if os(macOS)
    try await notifications.wait(false)
    try check(true,"WebSocket wakes the owner on claim")
    #endif
    _ = try await owner.synchronize()
    _ = try await friend.synchronize()
    guard let owned = try await owner.overview().candidate, let chosen = try await friend.overview().candidate else {
        throw PactError("No matching invitation")
    }
    let link = owned.id
    try check(chosen.id == link && owned.fingerprint == chosen.fingerprint,"both clients inspect the same invitation")
    try await friend.confirm(link,alias:"电脑")
    _ = try await owner.synchronize()
    _ = try await friend.synchronize()
    try check(try await friend.overview().contacts.isEmpty,"one-sided confirmation cannot establish a binding")
    try await owner.confirm(link,alias:"同学")
    _ = try await owner.synchronize()
    _ = try await friend.synchronize()
    try check(try await owner.overview().contacts.first?.alias == "同学","dual approval creates a durable contact")
    try check(try await friend.overview().contacts.first?.alias == "电脑","contact names are local")
    let other = try PactClient(root:root.appendingPathComponent("other"),
        vault:EncryptedVault(directory:root.appendingPathComponent("other"),testKey:Data.random(32)))
    do {
        try await other.claim(code)
        throw PactError("replayed code unexpectedly worked")
    } catch let error as APIError { try check(error.code == "invite_unavailable","one-use code is consumed") }

    func deliver(_ sender: PactClient, _ recipient: PactClient) async throws -> RequestItem {
        _ = try await sender.synchronize()
        _ = try await recipient.synchronize()
        let inbox = try await recipient.overview().incoming
        guard inbox.count == 1, let first = inbox.first else { throw PactError("Expected exactly one pending request") }
        return first
    }
    try await owner.startTest(link)
    let test = try await deliver(owner,friend)
    try check(test.request?.trial == true,"rehearsal requests are marked")
    try await friend.respond(test.id,approve:true)
    _ = try await friend.synchronize()
    _ = try await owner.synchronize()
    try await owner.testRelease()
    let releaseTest = try await deliver(owner,friend)
    try await friend.respond(releaseTest.id,approve:true)
    _ = try await friend.synchronize()
    _ = try await owner.synchronize()
    try check(try await owner.overview().trial?.passed == true,"pairing rehearsal verifies both signatures")
    try await owner.endTest()

    let dropped = try await owner.select(app)
    try await owner.send(dropped,to:link)
    let stale = try await deliver(owner,friend)
    try await owner.cancel(dropped)
    try await friend.respond(stale.id,approve:true)
    _ = try await friend.synchronize()
    _ = try await owner.synchronize()
    try check(try await owner.overview().records.isEmpty,"late network receipt cannot resurrect a cancelled draft")

    let id = try await owner.select(app)
    try await owner.send(id,to:link)
    let denied = try await deliver(owner,friend)
    try await friend.respond(denied.id,approve:false)
    _ = try await friend.synchronize()
    _ = try await owner.synchronize()
    try check(try await owner.overview().denied[id] == "同学","denial returns to the original owner")
    try await owner.send(id,to:link)
    let ref = try await deliver(owner,friend)
    let reopened = try PactClient(root:b,vault:friendVault)
    try check(try await reopened.overview().incoming.map(\.id) == [ref.id],"an offline request reopens from the durable inbox")
    try await reopened.respond(ref.id,approve:true)
    let keeper = try PactClient(root:b,vault:friendVault)
    try check(try await keeper.overview().queued.count == 1,"saved receipt and key survive closing before delivery")
    _ = try await keeper.synchronize()
    let local = try PactClient(root:a,vault:ownerVault)
    _ = try await local.synchronize()
    let receipt = try await local.overview()
    try check(receipt.device == initial.device && receipt.records.first?.phase == .ready,"offline receipt verified after relaunch")
    try await local.apply(id,release:false)
    _ = try await local.synchronize()
    _ = try await keeper.synchronize()
    guard let locked = try await keeper.overview().held.first(where:{ $0.delegation == id }) else {
        throw PactError("No locked entry")
    }
    try check(locked.phase == .locked && locked.hasKey,"the assigned friend sees the actual lock")
    do {
        try await local.unlink(link)
        throw PactError("forgot active keeper")
    } catch let error as PactError {
        try check(error.localizedDescription.contains("委托"),"active lock cannot lose its paired keeper locally")
    }
    try await local.send(id,to:link)
    let request = try await deliver(local,keeper)
    try check(request.request?.release == true,"a request refers to the original public key")
    try await keeper.respond(request.id,approve:false)
    _ = try await keeper.synchronize()
    _ = try await local.synchronize()
    try check(try await local.overview().records.first?.phase == .locked,"denied unlock preserves the lock")
    try await keeper.give(locked.id)
    _ = try await keeper.synchronize()
    let restored = try PactClient(root:a,vault:ownerVault)
    _ = try await restored.synchronize()
    try check(try await restored.overview().records.isEmpty,"verified friend approval automatically restores access")
    try check(try AppTarget.inspect(app) == receipt.records.first?.target,"remote grant restores the exact original file")
    _ = try await keeper.synchronize()
    try check(try await keeper.overview().held.first { $0.delegation == id }?.phase == .released,
              "release confirmation reaches the keeper")
    try await restored.unlink(link)
    _ = try await keeper.synchronize()
    try check(try await keeper.overview().contacts.isEmpty,"revocation reaches the other device")
}
#endif
