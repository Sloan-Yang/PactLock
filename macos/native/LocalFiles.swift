import Foundation
#if canImport(CryptoKit)
import CryptoKit
import Security
import Darwin
#else
import Crypto
import Glibc
#endif

enum LocalFiles {
    static let fm = FileManager.default
    static func directory(_ url: URL) throws {
        try fm.createDirectory(at: url, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        var info = stat()
        try require(lstat(url.path, &info) == 0 && (info.st_mode & S_IFMT) == S_IFDIR &&
                    info.st_uid == getuid(), "请检查本机记录目录。")
    }
    static func exists(_ url: URL) throws -> Bool {
        var info = stat()
        if lstat(url.path, &info) == 0 { return true }
        if errno == ENOENT { return false }
        throw PactError("无法读取文件位置，请检查权限。")
    }
    static func read(_ url: URL, limit: Int = 8192, owned: Bool = false) throws -> Data {
        let fd = open(url.path,O_RDONLY | O_CLOEXEC | O_NOFOLLOW | O_NONBLOCK)
        try require(fd >= 0, "无法打开 \(url.lastPathComponent)。")
        let file = FileHandle(fileDescriptor:fd,closeOnDealloc:true)
        defer { try? file.close() }
        var info = stat()
        try require(fstat(fd,&info) == 0 && (info.st_mode & S_IFMT) == S_IFREG &&
            info.st_size > 0 && info.st_size <= limit && (!owned || (info.st_uid == getuid() && info.st_nlink == 1)),
            "文件类型、大小或所有者不正确。")
        let data = try file.read(upToCount: limit+1) ?? Data()
        try require(data.count == info.st_size, "文件已发生变化。")
        return data
    }
    static func text(_ file: URL, limit: Int = 8192) throws -> String {
        guard let value = try String(data: read(file,limit:limit), encoding:.utf8) else { throw PactError("文件编码无效。") }
        return value.trimmingCharacters(in: CharacterSet(charactersIn:"\u{feff}\n\r"))
    }
    // Never overwrite a chosen backup. Only internal records use atomic replacement.
    static func write(_ data: Data, to url: URL, replace: Bool = false) throws {
        let folder = url.deletingLastPathComponent()
        let tmp = replace ? folder.appendingPathComponent(".\(UUID().uuidString).tmp") : url
        let fd = open(tmp.path,O_CREAT | O_EXCL | O_WRONLY | O_NOFOLLOW | O_CLOEXEC,0o600)
        try require(fd >= 0, errno == EEXIST ? "文件已存在，请选择新文件名。" : "无法写入所选目录。")
        let output = FileHandle(fileDescriptor:fd,closeOnDealloc:true)
        var complete = false
        defer {
            try? output.close()
            if !complete && replace { unlink(tmp.path) }
        }
        try output.write(contentsOf:data)
        try output.synchronize()
        try output.close()
        try require(try read(tmp,limit:data.count,owned:true) == data, "写入后核验失败。")
        if replace { try require(rename(tmp.path,url.path) == 0, "无法保存最新记录。") }
        complete = true
        let parent = open(folder.path,O_DIRECTORY | O_RDONLY | O_CLOEXEC)
        if parent >= 0 { _ = fsync(parent); close(parent) }
    }
    static func export(_ raw: String, to file: URL, ext: String) throws {
        try require(file.pathExtension.lowercased() == ext, "请使用 .\(ext) 扩展名。")
        try write(raw.bytes,to:file)
    }
}

struct EncryptedVault {
    private let file: URL
    private let secret: SymmetricKey
    private let context = "PactLock/macOS/native/1".bytes

    #if os(macOS)
    // Rebuilds retain the same application ID. The Keychain holds only
    // a random local wrapping key. Never reset a missing or denied key.
    init(directory: URL) throws {
        try LocalFiles.directory(directory)
        file = directory.appendingPathComponent("devices.v2")
        let query: [String:Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: "org.pactlock.client.devices",
            kSecAttrAccount as String: "PactLock Native v2",
            kSecAttrSynchronizable as String:false
        ]
        var read = query
        read[kSecReturnData as String] = true
        read[kSecMatchLimit as String] = kSecMatchLimitOne
        var result: CFTypeRef?
        let status = SecItemCopyMatching(read as CFDictionary,&result)
        if status == errSecSuccess, let bytes = result as? Data, bytes.count == 32 {
            secret = SymmetricKey(data:bytes)
        } else {
            let absent = try !LocalFiles.exists(file)
            try require(status == errSecItemNotFound && absent,
                        "无法打开本机钥匙串。请使用原账户允许访问，保留已有的设备资料。")
            var item = query
            let bytes = Data.random(32)
            item[kSecValueData as String] = bytes
            item[kSecAttrAccessible as String] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
            try require(SecItemAdd(item as CFDictionary,nil) == errSecSuccess, "无法保存到系统钥匙串。请解锁钥匙串后重试。")
            secret = SymmetricKey(data:bytes)
        }
    }
    #endif
    #if PACT_TEST
    init(directory: URL, testKey: Data) throws {
        try LocalFiles.directory(directory)
        file = directory.appendingPathComponent("devices.v2")
        secret = SymmetricKey(data:testKey)
    }
    #endif
    func load<T:Decodable>(_ type:T.Type) throws -> T? {
        guard try LocalFiles.exists(file) else { return nil }
        do {
            let box = try AES.GCM.SealedBox(combined: LocalFiles.read(file,limit:32*1024*1024,owned:true))
            return try JSONDecoder().decode(T.self,from:AES.GCM.open(box,using:secret,authenticating:context))
        } catch { throw PactError("设备资料无法解密，已保留原文件。请检查钥匙串和原账户。") }
    }
    func save<T:Encodable>(_ item:T) throws {
        let plain = try JSONEncoder().encode(item)
        let sealed = try AES.GCM.seal(plain,using:secret,authenticating:context)
        guard let bytes = sealed.combined, bytes.count <= 32*1024*1024 else { throw PactError("保管资料过大，请先备份。") }
        try LocalFiles.write(bytes,to:file,replace:true)
    }
}
