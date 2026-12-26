#if PACT_TEST
import Foundation

func testLegacy(_ root: URL) async throws {
    let dir = root.appendingPathComponent("Legacy")
    let client = try PactClient(root:dir,vault:nil)
    let list = try await client.overview()
    guard let item = list.records.first else { throw PactError("Missing legacy Mach-O record") }
    try check(list.invalid == 0 && item.phase == .locked && item.keeper == nil,
              "Swift reads the legacy signed JSON and file identity, without a Keychain login")
    try await client.importFile(item.id,file:dir.appendingPathComponent("friend.release"))
    try check(try await client.overview().records.isEmpty,"legacy WebCrypto release applies offline")
    let key = try PactKey(for:item.request())
    let file = dir.appendingPathComponent("swift.pkey")
    try LocalFiles.export(key.raw,to:file,ext:"pkey")
    let offline = try OfflineDocuments(file:file)
    try offline.export(release:false,to:dir.appendingPathComponent("swift.receipt"))
    try offline.export(release:true,to:dir.appendingPathComponent("swift.release"))
}
#endif
