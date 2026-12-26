import Foundation

// The same directory and JSON schema used by deployed desktop versions.
// Owner records contain public verification data only. Lock and release
// checkpoints must survive termination between the write and fchmod.
struct Records {
    private let folder: URL
    init(root: URL) throws {
        folder = root.appendingPathComponent("Records",isDirectory:true)
        try LocalFiles.directory(folder)
    }
    func url(_ id: String) throws -> URL {
        try require(id.isHex(56), "委托编号有误。")
        return folder.appendingPathComponent(id + ".json")
    }
    func read(_ id: String) throws -> MacRecord {
        let data = try LocalFiles.read(url(id),limit:32768,owned:true)
        var record = try JSONDecoder().decode(MacRecord.self,from:data)
        try require(record.id == id)
        try record.validate()
        // Permission denial or a crash before executing the change can be
        // identified only by a complete match to the original, runnable app.
        if record.phase == .locking,
           (try? AppTarget.inspect(URL(fileURLWithPath:record.target.bundle))) == record.target {
            record.phase = .ready
        }
        return record
    }
    func list() throws -> (items:[MacRecord],invalid:Int) {
        var result = [MacRecord](), invalid = 0
        for file in try FileManager.default.contentsOfDirectory(at:folder,includingPropertiesForKeys:nil)
          where file.pathExtension == "json" {
            do { result.append(try read(file.deletingPathExtension().lastPathComponent)) }
            catch { invalid += 1 }
        }
        return (result.sorted { $0.label.localizedStandardCompare($1.label) == .orderedAscending }, invalid)
    }
    func completed() throws -> [MacRecord] {
        let files = try FileManager.default.contentsOfDirectory(at:folder,includingPropertiesForKeys:nil)
        return files.filter { $0.lastPathComponent.hasSuffix(".json.done") }.compactMap { url in
            guard let data = try? LocalFiles.read(url,limit:32768,owned:true),
                let item = try? JSONDecoder().decode(MacRecord.self,from:data),
                item.phase == .unlocking && url.lastPathComponent == item.id + ".json.done",
                (try? item.validate()) != nil else { return nil }
            return item
        }
    }
    func finish(_ id: String) throws { try FileManager.default.removeItem(at:url(id).appendingPathExtension("done")) }
    private func write(_ record: MacRecord, replace: Bool) throws {
        try record.validate()
        try LocalFiles.write(JSONEncoder().encode(record),to:url(record.id),replace:replace)
    }
    func select(_ app: URL) throws -> MacRecord {
        let records = try list()
        if let old = records.items.first(where: { $0.target.bundle == app.path }) { return old }
        try require(records.invalid == 0, "有无法读取的旧委托，请先核对原记录。")
        let record = try MacRecord(target:AppTarget.inspect(app))
        try write(record,replace:false)
        return record
    }
    func cancel(_ id: String) throws {
        let current = try read(id)
        try require(current.phase.cancellable, "锁定已经生效，需要原保管人授权解锁。")
        try FileManager.default.removeItem(at:url(id))
    }
    func startOver(_ id: String, exportTo path: URL? = nil) throws -> MacRecord {
        let old = try read(id)
        try require(old.phase.cancellable, "锁定已经开始，不能更换密钥。")
        let current = try AppTarget.inspect(URL(fileURLWithPath:old.target.bundle))
        try require(current == old.target,"应用已更新，请取消旧委托后重新选择。")
        var fresh = try MacRecord(target:current)
        if let path { try export(&fresh,to:path) }
        try require(try read(id) == old, "委托已变化，请刷新。")
        try write(fresh,replace:false)
        do { try cancel(id) }
        catch { try? cancel(fresh.id); throw error }
        return fresh
    }
    private func export(_ record:inout MacRecord,to url:URL) throws {
        let key = try PactKey(for:record.request())
        try LocalFiles.export(key.raw,to:url,ext:"pkey")
        record.pub = key.pub
        record.exportFile = url.path
        record.phase = .offline
    }
    func exportKey(_ id:String,to file:URL) throws {
        var record = try read(id)
        try require(record.phase == .draft,"请先核对原委托。")
        try export(&record,to:file)
        try write(record,replace:true)
    }
    func receive(_ id:String, raw:String, peer:String? = nil) throws {
        var record = try read(id)
        if let peer {
            try require(record.exportFile == nil && (record.keeper == nil || record.keeper == peer),
                        "设备与原保管人不一致。")
        }
        try record.receive(raw,from:peer)
        try write(record,replace:true)
    }
    func protectCopies(_ id:String) throws {
        var item = try read(id)
        try require(item.phase == .locked && !item.guarding, "当前委托状态已变化。")
        item.copies = true
        try write(item,replace:true)
    }
    // After an explicit local confirmation, an original which has been
    // uninstalled may be retired without touching the replacement.
    func retireRemoved(_ id:String) throws -> MacRecord {
        var record = try read(id)
        try require([.permitted,.unlocking].contains(record.phase) && record.target.originalRemoved,
                    "请先核对原件和解锁许可。")
        try record.request(true).verify(record.permit ?? "")
        record.phase = .unlocking
        try write(record,replace:true)
        try close(record)
        return record
    }
    private func close(_ record:MacRecord) throws {
        let path = try url(record.id)
        if record.exportFile != nil { try FileManager.default.removeItem(at:path) }
        else { try FileManager.default.moveItem(at:path,to:path.appendingPathExtension("done")) }
    }
    func apply(_ id:String, release:Bool) throws -> MacRecord {
        let record = try read(id)
        try require(release ? [.permitted,.unlocking].contains(record.phase) : [.ready,.locking].contains(record.phase),
                    release ? "请先取得有效的解锁许可。" : "请先取得保管回执。")
        if !release, let path = record.exportFile {
            try require(try !LocalFiles.exists(URL(fileURLWithPath:path)), "密钥还在导出位置。请先交给朋友并移走本地副本。")
        }
        var saved = record
        try record.target.apply(release:release) {
            try require(try read(id) == record,"委托已变化，未修改权限。")
            if !release { saved.copies = true }
            saved.phase = release ? .unlocking : .locking
            try write(saved,replace:true)
        }
        if release {
            try close(saved)
        } else {
            saved.phase = .locked
            try write(saved,replace:true)
        }
        return saved
    }
}
