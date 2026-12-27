import SwiftUI
import AppKit
import UniformTypeIdentifiers

let productTitle = "网瘾戒毒锁·PactLock"

enum Page { case local, friend }

@MainActor final class DesktopModel: ObservableObject {
    @Published var data = Overview()
    @Published var page = Page.local
    @Published var selected = ""
    @Published var busy = false
    @Published var status = "正在连接"
    @Published var message = ""
    @Published var offline: OfflineDocuments?
    @Published var devices = false
    @Published var showStar = false
    @Published var vaultWarning = ""
    @Published var online = false
    @Published var startupError = ""
    @Published var copyStartupHint = ""
    @Published private(set) var shareUsage = UserDefaults.standard.bool(forKey:"shareUsage")
    private var nextReport = Date.distantPast
    func changeUsage(_ enabled: Bool) {
        if enabled && !confirm("分享使用统计？","允许 PactLock 通过现有设备连接上报系统、版本和锁定成功次数。不含应用名称、路径、消息或密钥，可随时关闭。","允许") { return }
        shareUsage = enabled
        UserDefaults.standard.set(enabled, forKey:"shareUsage")
        if enabled { reportUsage() }
    }
    func reportUsage(locked: Bool = false) {
        guard shareUsage, let api = client?.api, vaultWarning.isEmpty, locked || Date() >= nextReport,
              let version = Bundle.main.object(forInfoDictionaryKey:"CFBundleShortVersionString") as? String else { return }
        nextReport = Date().addingTimeInterval(86400)
        Task { if shareUsage { try? await api.usage(version:version,locked:locked) } }
    }
    private let copies = CopyObserver()
    private var registerAfterLock = false
    func enableCopyStartup() { registerAfterLock = true }
    private(set) var client: PactClient?
    private var root: URL?
    private var started = false
    private var socket: Task<Void,Never>?
    private var timer: Task<Void,Never>?
    private var toast: Task<Void,Never>?
    private var updating = false
    private var scheduleAgain = false
    private var connected = false
    private var lastFailure = ""
    private var nextSync = Date.distantPast
    var current: MacRecord? { data.records.first { $0.id == selected } ?? data.records.first }
    var pending: Int { data.incoming.count }
    var ready: Bool {
        #if PACT_UI_PREVIEW
        return !busy
        #else
        return !busy && client != nil
        #endif
    }

    func start() {
        guard !started else { return }
        started = true
        startupError = ""
        Task {
            do {
                let support = try FileManager.default.url(for:.applicationSupportDirectory,in:.userDomainMask,
                                                          appropriateFor:nil,create:true)
                let folder = support.appendingPathComponent("PactLock",isDirectory:true)
                root = folder
                try LocalFiles.directory(folder)
                let local = folder.appendingPathComponent("Native",isDirectory:true)
                do {
                    let vault = try EncryptedVault(directory:local)
                    client = try PactClient(root:folder,vault:vault)
                    vaultWarning = ""
                } catch {
                    // Keychain denial must not hide local locks or prevent an
                    // offline release signed by the original keeper.
                    client = try PactClient(root:folder,vault:nil)
                    vaultWarning = error.localizedDescription
                    status = "离线文件"
                }
                try await reload()
                if vaultWarning.isEmpty { connect() }
            } catch {
                startupError = error.localizedDescription
                started = false
            }
        }
    }
    func retryOpening() {
        guard !busy, !updating else { return }
        started = false
        start()
    }
    private func connect() {
        guard let client, timer == nil else { return }
        let api = client.api
        timer = Task { [weak self] in
            while !Task.isCancelled {
                if let self, Date() >= self.nextSync { await self.synchronize() }
                try? await Task.sleep(nanoseconds:1_000_000_000)
            }
        }
        socket = Task { [weak self] in
            var delay: UInt64 = 3
            while !Task.isCancelled {
                do {
                    try await api.listen { [weak self] ready in
                        await self?.wake(ready)
                    }
                } catch { }
                if Task.isCancelled { break }
                if self?.connected == true { delay = 3 }
                self?.connected = false
                if self?.online == true { self?.status = "自动同步中" }
                try? await Task.sleep(nanoseconds:delay * 1_000_000_000)
                delay = min(45,delay*2)
            }
        }
    }
    private func wake(_ ready: Bool) async {
        if ready { connected = true }
        await synchronize()
    }
    private func reload() async throws {
        guard let client else { return }
        let previous = pending
        let view = try await client.overview()
        data = view
        copies.update(self)
        if registerAfterLock {
            registerAfterLock = false
            copies.requestLoginItem()
        }
        if !view.records.contains(where:{ $0.id == selected }) { selected = view.records.first?.id ?? "" }
        let count = view.incoming.count
        NSApp.dockTile.badgeLabel = count == 0 ? nil : String(count)
        if count > previous && !NSApp.isActive { NSApp.requestUserAttention(.informationalRequest) }
    }
    private func synchronize() async {
        guard let client, vaultWarning.isEmpty else { return }
        guard !updating else { scheduleAgain = true; return }
        updating = true
        defer {
            updating = false
            if scheduleAgain { nextSync = Date(); scheduleAgain = false }
        }
        do {
            let notices = try await client.synchronize()
            try await reload()
            online = true
            reportUsage()
            status = connected ? "实时在线" : "自动同步中"
            if let notice = notices.last, lastFailure != notice { inform(notice) }
            lastFailure = notices.last?.contains("继续解锁") == true ? (notices.last ?? "") : ""
            let seconds = data.workPending ? 1 : data.intent != nil ? 4 : connected ? 32 : 9
            nextSync = Date().addingTimeInterval(TimeInterval(seconds))
        } catch {
            online = false
            status = "离线 · 自动重连中"
            if !(error is URLError) && lastFailure != error.localizedDescription {
                inform(error.localizedDescription)
                lastFailure = error.localizedDescription
            }
            try? await reload()
            nextSync = Date().addingTimeInterval((error as? APIError)?.code == "rate_limited" ? 60 : 12)
        }
    }

    typealias Job = @MainActor (PactClient) async throws -> Void
    func run(_ operation: @escaping Job) {
        guard let client, !busy else { return }
        busy = true
        Task {
            do {
                try await operation(client)
                try await reload()
            } catch {
                try? await reload()
                showError(error)
            }
            busy = false
            if !vaultWarning.isEmpty { return }
            await synchronize()
        }
    }
    func inform(_ text: String) {
        message = text
        toast?.cancel()
        toast = Task { [weak self] in
            do { try await Task.sleep(nanoseconds:5_000_000_000) } catch { return }
            if self?.message == text { self?.message = "" }
        }
    }
    func showError(_ error: Error) {
        let alert = NSAlert()
        alert.messageText = "操作未完成"
        alert.informativeText = error.localizedDescription
        alert.addButton(withTitle:"知道了")
        alert.runModal()
    }
    func confirm(_ title: String, _ detail: String, _ button: String) -> Bool {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = detail
        alert.addButton(withTitle:button)
        alert.addButton(withTitle:"取消")
        return alert.runModal() == .alertFirstButtonReturn
    }
    func inviteStar() {
        guard let marker = root?.appendingPathComponent("star-invite-shown"),
              (try? LocalFiles.exists(marker)) == false,
              (try? LocalFiles.write(Data([1]),to:marker)) != nil else { return }
        showStar = true
    }
    func star() {
        showStar = false
        if let url = URL(string:"https://github.com/Sloan-Yang/PactLock") { NSWorkspace.shared.open(url) }
    }
}

@MainActor enum FilePanels {
    static func open(_ title: String, ext: String) -> URL? {
        let panel = NSOpenPanel()
        panel.title = title
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        panel.resolvesAliases = false
        if ext == "app" {
            panel.allowedContentTypes = [.applicationBundle]
            panel.directoryURL = URL(fileURLWithPath:"/Applications")
            panel.treatsFilePackagesAsDirectories = false
        } else if ext == "image" {
            panel.allowedContentTypes = [.image]
        } else if let type = UTType(filenameExtension:ext) { panel.allowedContentTypes = [type] }
        return panel.runModal() == .OK ? panel.url : nil
    }
    static func save(_ title: String, name: String, ext: String) -> URL? {
        let panel = NSSavePanel()
        panel.title = title
        panel.nameFieldStringValue = name + "." + ext
        panel.canCreateDirectories = true
        if let type = UTType(filenameExtension:ext) { panel.allowedContentTypes = [type] }
        guard panel.runModal() == .OK, let file = panel.url else { return nil }
        return file.pathExtension.isEmpty ? file.appendingPathExtension(ext) : file
    }
}
