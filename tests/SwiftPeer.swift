// Interop peer for tests/NativeInterop.cs --native-client, or --native-mac
// with the PACT_FIXTURE made by tests/native-mac.sh --peer. Run with the
// disposable loopback service. Pipe the first two output lines from Windows
// to stdin and the single fingerprint response back to that Windows process.
#if PACT_TEST
import Foundation

@main struct SwiftPeer {
    static func main() async {
        do {
            let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
            try LocalFiles.directory(root)
            defer { try? FileManager.default.removeItem(at:root) }
            let client = try PactClient(root:root,vault:EncryptedVault(directory:root,testKey:Data.random(32)))
            func until(_ stage: String, _ check: (Overview) -> Bool) async throws -> Overview {
                for _ in 0..<40 {
                    _ = try await client.synchronize()
                    let data = try await client.overview()
                    if check(data) { return data }
                    try await Task.sleep(nanoseconds:420_000_000)
                }
                throw PactError("Peer timeout at \(stage)")
            }
            guard let code = readLine() else { throw PactError("missing code") }
            try await client.claim(code)
            let first = try await until("fingerprint") { $0.candidate != nil }
            guard let pending = first.candidate, readLine() == pending.fingerprint.replacingOccurrences(of:" ",with:"")
            else { throw PactError("fingerprint mismatch") }
            FileHandle.standardOutput.write((pending.fingerprint.replacingOccurrences(of:" ",with:"")+"\n").bytes)
            try await client.confirm(pending.id,alias:"Windows test")
            _ = try await until("binding") { $0.contacts.count == 1 }
            for release in [false,true] {
                let page = try await until("request") { $0.incoming.count == 1 }
                guard let request = page.incoming.first, request.request?.trial == true,
                      request.request?.release == release else { throw PactError("wrong request") }
                try await client.respond(request.id,approve:true)
                _ = try await client.synchronize()
            }
            try await client.startTest(pending.id)
            _ = try await until("receipt") { $0.trial?.pub != nil }
            try await client.testRelease()
            _ = try await until("grant") { $0.trial?.passed == true }
            if let folder = ProcessInfo.processInfo.environment["PACT_FIXTURE"] {
                let request = try await until("Windows fixture") { $0.incoming.count == 1 }
                guard let item = request.incoming.first, item.request?.label == "MacPeerFixture.exe" else {
                    throw PactError("Expected a Windows fixture")
                }
                try await client.respond(item.id,approve:true)
                let list = try await until("Windows lock") { $0.held.contains { $0.phase == .locked } }
                guard let record = list.held.first(where:{ $0.phase == .locked && $0.hasKey }) else {
                    throw PactError("Missing Windows custody key")
                }
                try await client.give(record.id)
                _ = try await until("Windows release") { $0.held.contains { $0.id == record.id && $0.phase == .released } }
                let bundle = URL(fileURLWithPath:folder).appendingPathComponent("Sample.app")
                let target = try AppTarget.inspect(bundle)
                let ref = try await client.select(bundle)
                try await client.send(ref,to:pending.id)
                _ = try await until("Mac receipt") { $0.records.first?.phase == .ready }
                try await client.apply(ref,release:false)
                try require(!FileManager.default.isExecutableFile(atPath:target.binary),"Temporary application not blocked")
                _ = try await until("Mac release") { $0.records.isEmpty && $0.queued.isEmpty }
                try require(try AppTarget.inspect(bundle) == target,"Original executable not restored")
                FileHandle.standardError.write("PASS Swift applied the Windows grant to the isolated Mac app\n".bytes)
            }
            FileHandle.standardError.write("PASS Swift and Windows exchanged both custody requests and release signatures\n".bytes)
        } catch { FileHandle.standardError.write((error.localizedDescription + "\n").bytes); exit(1) }
    }
}
#endif
