import AppKit
import ServiceManagement

// Workspace events are per login session. Check only user-selected bundle
// identifiers and never write to an application discovered at runtime.
@MainActor
final class CopyObserver: NSObject {
    private weak var model: DesktopModel?
    private var records = [String:[String]]()
    private var checking = Set<pid_t>()
    private var observerActive = false
    private let addedByGuard = "PactCopyRegisteredByGuard"
    private var unregistering = false

    func update(_ model: DesktopModel) {
        self.model = model
        let active = model.data.records.filter(\.guarding)
        let next = Dictionary(grouping:active,by:{ $0.target.identifier }).mapValues { $0.map(\.id).sorted() }
        let changed = next != records
        records = next
        let center = NSWorkspace.shared.notificationCenter
        if records.isEmpty {
            if observerActive {
                center.removeObserver(self)
                observerActive = false
            }
            model.copyStartupHint = ""
            if model.data.invalid == 0 { removeLoginItem() }
            return
        }
        if !observerActive {
            for name in [NSWorkspace.didLaunchApplicationNotification,NSWorkspace.didActivateApplicationNotification] {
                center.addObserver(self,selector:#selector(received(_:)),name:name,object:nil)
            }
            observerActive = true
        }
        if changed {
            for app in NSWorkspace.shared.runningApplications { inspect(app) }
        }
        reportLoginStatus()
    }

    // Called only following explicit local lock/upgrade confirmation. Merely
    // opening the app never overrides a disabled login item.
    func requestLoginItem() {
        guard !records.isEmpty, !unregistering else { return }
        let service = SMAppService.mainApp
        if service.status == .notRegistered && Bundle.main.bundlePath.hasPrefix("/Applications/") {
            do {
                try service.register()
                UserDefaults.standard.set(true,forKey:addedByGuard)
            } catch { /* Explain how to resume manually in the lock view. */ }
        }
        reportLoginStatus()
    }
    private func reportLoginStatus() {
        switch SMAppService.mainApp.status {
        case .enabled: model?.copyStartupHint = ""
        case .requiresApproval: model?.copyStartupHint = "请在「系统设置 → 通用 → 登录项」允许 PactLock 登录时启动。"
        default: model?.copyStartupHint = "登录启动未开启。请在登录后打开 PactLock，保持副本防护运行。"
        }
    }
    private func removeLoginItem() {
        let preferences = UserDefaults.standard
        guard !unregistering, preferences.bool(forKey:addedByGuard) else { return }
        unregistering = true
        Task {
            defer { unregistering = false }
            guard records.isEmpty else { return }
            let service = SMAppService.mainApp
            do {
                if service.status == .enabled || service.status == .requiresApproval {
                    try await service.unregister()
                }
                preferences.removeObject(forKey:addedByGuard)
            } catch {
                model?.inform("请在系统设置的登录项中检查 PactLock。")
            }
        }
    }

    @objc private func received(_ note: Notification) {
        if let app = note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication {
            inspect(app)
        }
    }
    private func inspect(_ app: NSRunningApplication) {
        guard !app.isTerminated, app.activationPolicy == .regular,
              let identifier = app.bundleIdentifier, let ids = records[identifier],
              let bundle = app.bundleURL, let binary = app.executableURL,
              let client = model?.client else { return }
        let pid = app.processIdentifier
        guard pid > 1, pid != ProcessInfo.processInfo.processIdentifier, checking.insert(pid).inserted else { return }
        Task { @MainActor [weak self] in
            guard let self else { return }
            defer { self.checking.remove(pid) }
            for id in ids {
                // The actor rereads the signed delegation for every decision.
                @MainActor func stillRunning() -> Bool {
                    guard self.records[identifier]?.contains(id) == true else { return false }
                    return !app.isTerminated && app.processIdentifier == pid && app.bundleURL == bundle &&
                        app.executableURL == binary && app.bundleIdentifier == identifier
                }
                guard stillRunning(),
                      (try? await client.shouldClose(id,bundle:bundle,binary:binary,identifier:identifier)) == true,
                      stillRunning() else { continue }
                app.terminate()
                try? await Task.sleep(nanoseconds:1_000_000_000)
                if stillRunning(),
                   (try? await client.shouldClose(id,bundle:bundle,binary:binary,identifier:identifier)) == true,
                   stillRunning(), !app.forceTerminate() {
                    self.model?.inform("系统未能关闭受限副本，请检查应用权限。")
                }
                return
            }
        }
    }
}
