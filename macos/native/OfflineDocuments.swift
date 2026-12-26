import Foundation

struct OfflineDocuments: Equatable {
    let file: URL
    let request: PactRequest
    let recovery: URL?
    var needsRecovery: Bool { request.label == PactRequest.league }

    init(file: URL, recovery: URL? = nil) throws {
        self.file = file
        let key = try PactKey(LocalFiles.text(file))
        request = try key.unlock
        self.recovery = recovery
        if let recovery { _ = try archive(recovery) }
    }
    private func archive(_ file: URL) throws -> String {
        let contents = try LocalFiles.text(file,limit:524288)
        _ = try request.checkRecovery(contents,policy:request.recoveryBinding(contents))
        return contents
    }
    func attaching(_ url: URL) throws -> OfflineDocuments {
        let result = try Self(file:file,recovery:url)
        try require(result.request.raw == request.raw,"密钥文件已变化。请重新选择。")
        return result
    }
    func export(release: Bool, to output: URL) throws {
        let key = try PactKey(LocalFiles.text(file))
        try require(try key.unlock.raw == request.raw, "密钥文件已变化。请重新选择。")
        let reply = try key.reply(to:release ? request : key.request,offline:true)
        if release && needsRecovery {
            guard let recovery else { throw PactError("请先选择对应的 .plrestore 恢复包。") }
            let archive = try archive(recovery)
            let paired = output.deletingPathExtension().appendingPathExtension("release")
            try require(output.pathExtension.lowercased() == "plrestore" && !(try LocalFiles.exists(paired)),
                        "请选择新的 .plrestore 文件名，并确认同名许可不存在。")
            try LocalFiles.export(archive,to:output,ext:"plrestore")
            do { try LocalFiles.export(reply,to:paired,ext:"release") }
            catch { throw PactError("恢复包已保存，但解锁许可写入失败。请换一个位置重新导出整套文件。") }
        } else {
            try LocalFiles.export(reply,to:output,ext:release ? "release" : "receipt")
        }
    }
}
