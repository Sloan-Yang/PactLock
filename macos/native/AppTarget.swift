import Foundation
#if os(macOS)
import AppKit
import CryptoKit
import Darwin
#else
import Crypto
import Glibc
#endif

// Keep the previous Mac client's exact identity and file format. Only the
// user execute bit of a verified, user-owned main executable may be changed.
struct AppTarget: Codable, Equatable {
    let bundle, identifier, executable, dev, ino, digest: String
    let mode: Int
    var signingTeam: String?
    var identity: String {
        get throws {
            var fields: [Any] = [bundle,identifier,executable,dev,ino,digest,mode]
            if let signingTeam { fields += ["PactLock/mac/team/v1",signingTeam] }
            let json = try JSONSerialization.data(withJSONObject:fields,options:[.withoutEscapingSlashes])
            return String(json.digest.prefix(24))
        }
    }
    var label: String { URL(fileURLWithPath:bundle).lastPathComponent }
    var binary: String { bundle + "/Contents/MacOS/" + executable }
    var blocked: Int { mode & ~0o100 }

    static func canonical(_ path: String) throws -> String {
        guard let resolved = realpath(path,nil) else { throw PactError("应用不存在或已移动，请检查原安装位置。") }
        defer { free(resolved) }
        return String(cString: resolved)
    }
    private static func eligible(_ path: String) throws {
        let root = URL(fileURLWithPath:path)
        let home = FileManager.default.homeDirectoryForCurrentUser.path
        var local = path.hasPrefix(home + "/") || path.hasPrefix("/Applications/")
        #if PACT_TEST
        if let sandbox = ProcessInfo.processInfo.environment["PACT_FIXTURE"] {
            local = path.hasPrefix(sandbox + "/")
        }
        #endif
        let unsafe = root.deletingLastPathComponent().pathComponents.contains { component in
            component.hasPrefix(".") || ["app","xpc","framework","appex","bundle"].contains((component as NSString).pathExtension.lowercased())
        }
        try require(local && !unsafe && path.hasSuffix(".app") && root.lastPathComponent.visibleName &&
            !path.lowercased().hasPrefix("/applications/utilities/") &&
            !path.lowercased().hasPrefix(home.lowercased() + "/library/") &&
            !Bundle.main.bundlePath.hasPrefix(path + "/") && Bundle.main.bundlePath != path &&
            !path.unicodeScalars.contains { [.control,.format].contains($0.properties.generalCategory) } &&
            (try canonical(path)) == path,
            "只支持个人目录或「应用程序」下的独立应用。请选择原件，避开系统工具和链接。")
    }
    private static func readTarget<T>(_ path:String, known: AppTarget? = nil,
                                      _ body: (AppTarget, Int32, Int) throws -> T) throws -> T {
        try eligible(path)
        let plist = path + "/Contents/Info.plist"
        try require(try canonical(plist) == plist)
        let contents = try LocalFiles.read(URL(fileURLWithPath:plist),limit:4*1024*1024)
        guard let info = try PropertyListSerialization.propertyList(from:contents,format:nil) as? [String:Any],
              info["CFBundlePackageType"] as? String == "APPL",
              let identifier = info["CFBundleIdentifier"] as? String, identifier.visibleName,
              let name = info["CFBundleExecutable"] as? String, name.visibleName, name != ".", name != "..",
              !["com.apple","org.pactlock"].contains(where:{ identifier.lowercased() == $0 || identifier.lowercased().hasPrefix($0 + ".") }),
              !["pactlock","finder","dock","loginwindow","system settings"].contains(name.lowercased()) else {
            throw PactError("不能锁定系统应用、PactLock 或无效的应用包。")
        }
        let binary = path + "/Contents/MacOS/" + name
        try require(try canonical(binary) == binary, "主程序不能是链接。")
        let fd = open(binary,O_RDONLY | O_CLOEXEC | O_NOFOLLOW | O_NONBLOCK)
        try require(fd >= 0,"无法读取应用主程序。")
        let file = FileHandle(fileDescriptor:fd,closeOnDealloc:true)
        defer { try? file.close() }
        var infoBefore = stat()
        try require(fstat(fd,&infoBefore) == 0 && (infoBefore.st_mode & S_IFMT) == S_IFREG &&
            infoBefore.st_nlink == 1 && infoBefore.st_uid == getuid() && infoBefore.st_mode & 0o7000 == 0 &&
            infoBefore.st_size >= 32, "只支持当前用户拥有的普通应用。")
        let current = Int(infoBefore.st_mode & 0o777)
        let original = known?.mode ?? current
        try require(original >= 0 && original <= 0o777 && original & 0o100 != 0,
                    "主程序原本已受限制，未更改权限。")
        let header = try file.read(upToCount: 4) ?? Data()
        try require(["cffaedfe","feedfacf","cafebabe","bebafeca","cafebabf","bfbafeca"].contains(header.hex),
                    "只支持使用原生 Mac 主程序的应用。")
        var hash = SHA256()
        hash.update(data:header)
        while let part = try file.read(upToCount:1024*1024), !part.isEmpty { hash.update(data:part) }
        var target = AppTarget(bundle:path,identifier:identifier,executable:name,
                               dev:String(infoBefore.st_dev),ino:String(infoBefore.st_ino),
                               digest:Data(hash.finalize()).hex,mode:original)
        // Keep the previously verified team with this exact inode and digest.
        // A later certificate expiry must not prevent a signed release.
        if let known { target.signingTeam = known.signingTeam }
        else { target.signingTeam = CopyIdentity.team(of:URL(fileURLWithPath:path),identifier:identifier) }
        try require(known == nil || target == known, "应用已更新或被替换，未修改启动权限。")
        try target.check(fd,current)
        return try body(target,fd,current)
    }
    private func check(_ fd:Int32,_ permissions:Int) throws {
        var held = stat(), current = stat()
        try require(try Self.canonical(binary) == binary && lstat(binary,&current) == 0 &&
            fstat(fd,&held) == 0 && held.st_ino == current.st_ino && held.st_dev == current.st_dev &&
            String(held.st_dev) == dev && String(held.st_ino) == ino && held.st_nlink == 1 &&
            (current.st_mode & S_IFMT) == S_IFREG && held.st_uid == getuid() &&
            Int(held.st_mode & 0o7777) == permissions, "应用文件或权限刚刚发生变化，请重新检查。")
    }
    static func inspect(_ bundle: URL) throws -> AppTarget {
        try readTarget(bundle.path) { target,_,_ in
            try require(access(target.binary,X_OK) == 0, "应用不具备执行权限。")
            return target
        }
    }
    func apply(release: Bool, checkpoint: () throws -> Void) throws {
        try Self.readTarget(bundle,known:self) { _,fd,current in
            let wanted = release ? mode : blocked
            try require(current == mode || current == blocked, "其他程序改动了文件权限，已停止操作。")
            #if os(macOS)
            if !release {
                try require(!NSRunningApplication.runningApplications(withBundleIdentifier:identifier).contains {
                    $0.activationPolicy == .regular || $0.bundleURL?.path == bundle || $0.executableURL?.path == binary
                }, "请先完全退出应用，再确认锁定。")
            }
            #endif
            try checkpoint()
            try check(fd,current)
            if current != wanted {
                try require(fchmod(fd,mode_t(wanted)) == 0, "无法修改启动权限，请在「隐私与安全性 → 应用管理」中核对 PactLock 权限。")
            }
            do {
                try check(fd,wanted)
                let result = access(binary,X_OK)
                try require(release ? result == 0 : result != 0 && errno == EACCES, "启动权限核验失败，请保留原委托。")
            } catch {
                if !release && current != wanted { _ = fchmod(fd,mode_t(current)) }
                throw error
            }
        }
    }
}

enum Stage: String, Codable {
    case draft, offline, ready, locking, locked, permitted, unlocking
    var cancellable: Bool { [.draft,.offline,.ready].contains(self) }
    var title: String {
        switch self {
        case .draft: return "等待保管"
        case .offline: return "等待朋友回执"
        case .ready: return "待确认锁定"
        case .locking: return "锁定待核对"
        case .locked: return "已锁定"
        case .permitted: return "已获许可"
        case .unlocking: return "解锁待核对"
        }
    }
}

struct MacRecord: Codable, Identifiable, Equatable {
    let id: String
    let label: String
    let target: AppTarget
    var phase: Stage
    var pub, receipt, permit, exportFile, keeper: String?
    var trial: Bool?
    var copies: Bool?
    init(target: AppTarget) throws {
        self.target = target
        label = target.label
        id = try Data.random(16).hex + target.identity
        phase = .draft
        _ = try request()
    }
    func request(_ release: Bool = false) throws -> PactRequest {
        try require(!release || pub != nil)
        return try PactRequest(id:id,label:label,pub:release ? pub : nil)
    }
    func validate() throws {
        let suffix = try target.identity
        try require(id.isHex(56) && id.hasSuffix(suffix) && label == target.label && trial != true)
        let r = try request()
        if phase == .draft {
            try require(pub == nil && receipt == nil && exportFile == nil)
        } else if phase == .offline {
            try require(exportFile != nil)
            _ = try request(true)
        } else {
            try require(try r.verify(receipt ?? "") == pub, "保管回执无效。")
        }
        if phase == .permitted || phase == .unlocking {
            try request(true).verify(permit ?? "")
        }
    }
    mutating func receive(_ raw: String, from peer:String? = nil) throws {
        if phase == .locked || phase == .locking {
            try request(true).verify(raw)
            permit = raw
            phase = .permitted
        } else {
            try require(phase == .draft || phase == .offline,"当前无需回执。")
            var reply = raw
            if phase == .offline, let pub {
                let fields = raw.fields
                try require(fields.count == 3 && fields[0] == "Pact1-receipt" && fields[1] == id,"请选择对应的 .receipt 文件。")
                reply = "Pact1-paired|\(id)|\(pub)|\(fields[2])"
            }
            pub = try request().verify(reply)
            keeper = peer
            receipt = reply
            phase = .ready
        }
    }
}
