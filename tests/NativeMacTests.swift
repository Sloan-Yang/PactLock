#if PACT_TEST
import Foundation
#if os(macOS)
import Darwin
#else
import Glibc
#endif

func check(_ condition: Bool,_ message: String) throws {
    try require(condition,"FAIL " + message)
    print("PASS " + message)
}
func rejects(_ message:String,_ test: () throws -> Void) throws {
    do { try test() } catch { print("PASS " + message); return }
    throw PactError("FAIL " + message)
}
@main struct NativeMacTests {
    static func main() async {
        do {
            guard let folder = ProcessInfo.processInfo.environment["PACT_FIXTURE"] else { throw PactError("Missing disposable fixture") }
            let root = URL(fileURLWithPath:folder)
            let app = root.appendingPathComponent("Sample.app")
            let files = try Records(root:root)
            let first = try files.select(app)
            let key = try PactKey(for:first.request())
            let reply = try key.reply(to:first.request())
            let permit = try key.reply(to:key.unlock)
            try files.cancel(first.id)
            let next = try files.select(app)
            try check(next.id != first.id,"cancellation starts a fresh delegation")
            try rejects("late reply cannot reactivate a cancelled record") { try files.receive(first.id,raw:reply) }
            try rejects("new delegation rejects the old receipt") { try files.receive(next.id,raw:reply) }
            let duplicate = root.appendingPathComponent("Reinstalled.app")
            try FileManager.default.copyItem(at:app,to:duplicate)
            let copy = try AppTarget.inspect(duplicate)
            let copyBinary = URL(fileURLWithPath:copy.binary)
            let local = root.appendingPathComponent("Copy.pkey")
            try files.exportKey(next.id,to:local)
            let keeper = try PactKey(LocalFiles.text(local))
            try check(keeper.request.id == next.id,"private key reopens using CNG ECS2 format")
            try rejects("existing private key is never overwritten") { try LocalFiles.export(key.raw,to:local,ext:"pkey") }
            let receipt = try keeper.reply(to:keeper.request,offline:true)
            try files.receive(next.id,raw:receipt)
            try rejects("no lock while a local key still exists") { _ = try files.apply(next.id,release:false) }
            try files.cancel(next.id)
            try check(try LocalFiles.exists(local),"cancelling after a receipt preserves the exported key")
            try FileManager.default.removeItem(at:local)
            let old = try files.select(app)
            let fresh = try files.startOver(old.id)
            try files.exportKey(fresh.id,to:local)
            let offline = try PactKey(LocalFiles.text(local))
            try FileManager.default.removeItem(at:local)
            try files.receive(fresh.id,raw:offline.reply(to:offline.request,offline:true))
            _ = try files.apply(fresh.id,release:false)
            try check(access(fresh.target.binary,X_OK) != 0 && errno == EACCES,"Mac main executable is blocked")
            let reopened = try Records(root:root)
            try check(try reopened.read(fresh.id).phase == .locked,"persistent lock survives reopening")
            let locked = try reopened.read(fresh.id)
            try check(locked.guarding && !fresh.guarding, "copy protection starts with a confirmed lock and persists")
            let ownerAPI = try PactClient(root:root,vault:nil)
            try check(try await ownerAPI.shouldClose(fresh.id,bundle:duplicate,binary:copyBinary,identifier:copy.identifier),
                      "a renamed bundle with the original executable matches")
            try check(try !CopyIdentity.matches(locked.target,bundle:duplicate,binary:copyBinary,identifier:"org.unrelated.player"),
                      "unrelated bundle identifier is ignored")
            let savedBytes = try Data(contentsOf:copyBinary)
            try (savedBytes + Data([0])).write(to:copyBinary)
            try check(try !CopyIdentity.matches(locked.target,bundle:duplicate,binary:copyBinary,identifier:copy.identifier),
                      "changed unsigned content does not match by name or identifier")
            try savedBytes.write(to:copyBinary)
            var signed = locked.target
            signed.signingTeam = "A012345678"
            try check(try signed.identity != locked.target.identity, "team identity is bound to new delegations")
            try check(CopyIdentity.same(signed,identifier:copy.identifier,digest:"updated",team:signed.signingTeam),
                      "verified same-team updates match")
            try check(!CopyIdentity.same(signed,identifier:copy.identifier,digest:"updated",team:"B012345678"),
                      "a different signing team is ignored")
            try check(!CopyIdentity.same(signed,identifier:"org.unrelated.player",digest:signed.digest,team:signed.signingTeam),
                      "same publisher cannot select a sibling product")
            var legacy = locked
            legacy.copies = nil
            try LocalFiles.write(JSONEncoder().encode(legacy),to:reopened.url(fresh.id),replace:true)
            try check(try !reopened.read(fresh.id).guarding,"old locks keep their original scope until local confirmation")
            try reopened.protectCopies(fresh.id)
            try check(try reopened.read(fresh.id).guarding,"old lock can add the copy guard without a new key")
            try rejects("no cancellation after commitment") { try reopened.cancel(fresh.id) }
            try rejects("release requires the original friend") { try reopened.receive(fresh.id,raw:permit) }
            try rejects("locked app cannot regenerate a key") { _ = try reopened.startOver(fresh.id) }
            try rejects("no release without approval") { _ = try reopened.apply(fresh.id,release:true) }
            try reopened.receive(fresh.id,raw:offline.reply(to:offline.unlock))
            let path = fresh.target.binary
            try FileManager.default.moveItem(atPath:path,toPath:path + ".original")
            try FileManager.default.copyItem(atPath:path + ".original",toPath:path)
            try rejects("a replacement with identical bytes cannot receive the original's permissions") {
                _ = try reopened.apply(fresh.id,release:true)
            }
            try check(try reopened.read(fresh.id).guarding, "a pending release keeps copy protection")
            try FileManager.default.removeItem(atPath:path)
            try FileManager.default.moveItem(atPath:path + ".original",toPath:path)
            _ = try reopened.apply(fresh.id,release:true)
            try check(try AppTarget.inspect(app) == fresh.target && access(path,X_OK) == 0,
                      "signed release restores the exact original permissions")
            try rejects("a released delegation cannot close a matching application") { _ = try reopened.read(fresh.id) }
            let uninstall = try files.select(duplicate)
            let holder = try PactKey(for:uninstall.request())
            try files.receive(uninstall.id,raw:holder.reply(to:holder.request))
            _ = try files.apply(uninstall.id,release:false)
            let moved = root.appendingPathComponent("Removed.app")
            try FileManager.default.moveItem(at:duplicate,to:moved)
            try rejects("uninstall cannot close a lock without a signed permit") { _ = try files.retireRemoved(uninstall.id) }
            try FileManager.default.copyItem(at:app,to:duplicate)
            let replacement = try AppTarget.inspect(duplicate)
            try files.receive(uninstall.id,raw:holder.reply(to:holder.unlock))
            _ = try files.retireRemoved(uninstall.id)
            try check(try AppTarget.inspect(duplicate) == replacement,"uninstall completion leaves the replacement unchanged")
            try files.finish(uninstall.id)
            let alias = root.appendingPathComponent("Alias.app")
            try FileManager.default.createSymbolicLink(at:alias,withDestinationURL:app)
            try rejects("linked bundle is not eligible") { _ = try AppTarget.inspect(alias) }
            let aliasBinary = alias.appendingPathComponent("Contents/MacOS/" + copy.executable)
            try check(try !CopyIdentity.matches(locked.target,bundle:alias,binary:aliasBinary,identifier:copy.identifier),
                      "a symlink to a matching application is ignored")
            let owner = DeviceIdentity(), guest = DeviceIdentity()
            try owner.validate()
            try guest.validate()
            let code = DeviceIdentity.generateCode()
            try check(try DeviceIdentity.parse(code:"PactLock:2:" + code) == code,"QR code round-trip")
            var link = Link(id:Data.random(16).hex,owner:owner.id,guest:guest.id,invitation:DeviceIdentity.digest(code:code),
                            signing:guest.signing,agreement:guest.agreement,active:false,deadline:now()+300)
            link.owner_proof = try owner.proof(link)
            link.guest_proof = try guest.proof(link)
            link.active = true
            let peer = try owner.inspect(link)
            let reverse = try guest.inspect(Link(id:link.id,owner:owner.id,guest:guest.id,invitation:link.invitation,
                signing:owner.signing,agreement:owner.agreement,owner_proof:link.owner_proof,guest_proof:link.guest_proof,
                active:true,deadline:link.deadline))
            try check(peer.fingerprint == reverse.fingerprint,"both devices derive the same verified fingerprint")
            let msg = Message(type:"request",raw:key.request.raw)
            let sealed = try owner.seal(msg,to:peer)
            try check(try guest.open(Delivery(sender:owner.id,packet:sealed),from:reverse) == msg,"authenticated device envelope round-trip")
            try rejects("never transmit a Pact1 private key") { _ = try owner.seal(Message(type:"request",raw:key.raw),to:peer) }
            var changed = sealed
            changed.box = Data.random(88).url64
            try rejects("invalid delivery rejected") { _ = try guest.open(Delivery(sender:owner.id,packet:changed),from:reverse) }
            link.guest_proof = nil
            try rejects("both signatures required on an active link") { _ = try owner.inspect(link) }
            let master = Data.random(32)
            let vault = try EncryptedVault(directory:root,testKey:master)
            try vault.save([key.raw])
            let saved = try vault.load([String].self)
            try check(saved == [key.raw],"local private material reopens after authenticated encryption")
            try rejects("the wrong key cannot reset or open an existing vault") {
                _ = try EncryptedVault(directory:root,testKey:Data.random(32)).load([String].self)
            }
            if ProcessInfo.processInfo.environment["PACT_LEGACY_FIXTURE"] == "1" { try await testLegacy(root) }
            #if PACT_NETWORK_TEST
            try await testNetwork(root:root,app:app)
            #endif
            print("PASS native Mac test suite")
        } catch { FileHandle.standardError.write((error.localizedDescription + "\n").bytes); exit(1) }
    }
}
#endif
