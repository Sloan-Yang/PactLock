import Foundation
#if os(macOS)
import CryptoKit
import Security
import Darwin
#else
import Crypto
import Glibc
#endif

// Read-only identification is intentionally separate from AppTarget.apply.
// Copies never get chmod'd and an update never inherits the old file's mode.
enum CopyIdentity {
    static func team(of bundle: URL, identifier: String) -> String? {
        #if os(macOS)
        let defaults = SecCSFlags(rawValue:0)
        var code: SecStaticCode?
        var trust: SecRequirement?
        var raw: CFDictionary?
        guard SecStaticCodeCreateWithPath(bundle as CFURL,defaults,&code) == errSecSuccess,
              let code,
              SecRequirementCreateWithString("anchor apple generic" as CFString,defaults,&trust) == errSecSuccess,
              let trust,
              SecStaticCodeCheckValidity(code,SecCSFlags(rawValue:kSecCSStrictValidate),trust) == errSecSuccess,
              SecCodeCopySigningInformation(code,SecCSFlags(rawValue:kSecCSSigningInformation),&raw) == errSecSuccess,
              let info = raw as? [String:Any],
              let team = info[kSecCodeInfoTeamIdentifier as String] as? String,
              let signedID = info[kSecCodeInfoIdentifier as String] as? String, signedID == identifier,
              team.utf8.count == 10 && team.utf8.allSatisfy({ (48...57).contains($0) || (65...90).contains($0) }) else { return nil }
        return team
        #else
        return nil
        #endif
    }

    static func same(_ target: AppTarget, identifier: String, digest: String, team: String?) -> Bool {
        guard target.identifier == identifier, !identifier.isEmpty,
              !identifier.lowercased().hasPrefix("com.apple."), !identifier.lowercased().hasPrefix("org.pactlock") else { return false }
        if target.digest == digest { return true }
        guard let original = target.signingTeam, !original.isEmpty else { return false }
        return original == team
    }

    static func matches(_ target: AppTarget, bundle: URL, binary: URL, identifier: String) throws -> Bool {
        // Use the same POSIX paths as AppTarget. Foundation can shorten
        // /private/var to /var when resolving an otherwise identical URL.
        let path = bundle.path
        let plistPath = path + "/Contents/Info.plist"
        guard bundle.isFileURL, binary.isFileURL, identifier == target.identifier,
              bundle.pathExtension.lowercased() == "app",
              !path.hasPrefix("/System/"), !path.hasPrefix("/Applications/Utilities/"),
              !path.hasPrefix("/Library/Apple/"), path != Bundle.main.bundlePath,
              binary.path == path + "/Contents/MacOS/" + binary.lastPathComponent,
              (try? AppTarget.canonical(path)) == path,
              (try? AppTarget.canonical(binary.path)) == binary.path,
              (try? AppTarget.canonical(plistPath)) == plistPath else { return false }
        let plist = URL(fileURLWithPath:plistPath)
        let info = try LocalFiles.read(plist,limit:4*1024*1024)
        guard let data = try PropertyListSerialization.propertyList(from:info,format:nil) as? [String:Any],
              data["CFBundlePackageType"] as? String == "APPL", data["CFBundleIdentifier"] as? String == identifier,
              data["CFBundleExecutable"] as? String == binary.lastPathComponent else { return false }
        let fd = open(binary.path,O_RDONLY | O_CLOEXEC | O_NOFOLLOW | O_NONBLOCK)
        guard fd >= 0 else { return false }
        let file = FileHandle(fileDescriptor:fd,closeOnDealloc:true)
        defer { try? file.close() }
        var before = stat(), after = stat()
        guard fstat(fd,&before) == 0, before.st_mode & S_IFMT == S_IFREG, before.st_mode & 0o7000 == 0 else { return false }
        var hash = SHA256()
        while let n = try file.read(upToCount:1024*1024), !n.isEmpty { hash.update(data:n) }
        let digest = Data(hash.finalize()).hex
        let team = digest == target.digest || target.signingTeam == nil ? nil : CopyIdentity.team(of:bundle,identifier:identifier)
        guard lstat(binary.path,&after) == 0, before.st_ino == after.st_ino, before.st_dev == after.st_dev,
              before.st_size == after.st_size else { return false }
        return same(target,identifier:identifier,digest:digest,team:team)
    }
}

extension AppTarget {
    var originalRemoved: Bool {
        var current = stat()
        guard lstat(binary,&current) == 0 else { return errno == ENOENT }
        return current.st_mode & S_IFMT == S_IFREG && (String(current.st_dev) != dev || String(current.st_ino) != ino)
    }
}
extension MacRecord {
    var guarding: Bool {
        guard copies == true else { return false }
        return [.locking,.locked,.permitted,.unlocking].contains(phase)
    }
}
extension PactClient {
    func shouldClose(_ id: String,bundle: URL,binary: URL,identifier: String) throws -> Bool {
        let record = try records.read(id)
        guard record.guarding else { return false }
        return try CopyIdentity.matches(record.target,bundle:bundle,binary:binary,identifier:identifier)
    }
    func protectCopies(_ id: String) throws { try records.protectCopies(id) }
    func finishRemoved(_ id: String) throws {
        let result = try records.retireRemoved(id)
        guard vault != nil else { return }
        try change { state in
            state.retireRequests(id)
            _ = try state.announce(result,released:true)
        }
        if result.exportFile == nil && box.announced[id]?.released == true { try records.finish(id) }
    }
}
