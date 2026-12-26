import SwiftUI

extension DesktopModel {
    func answer(_ item: RequestItem, approve: Bool) {
        guard let request = item.request, let peer = data.contact(item.link) else { return }
        let held = data.held(for:item)
        var imported: URL?
        if approve {
            let reason: String
            if request.trial {
                reason = "这是配对测试。只验证双方的消息与签名，不修改任何应用。"
            } else if request.release {
                reason = "会把「\(request.label)」的签名许可发给对方，匹配的恢复包会一起发送。"
            } else if request.label == PactRequest.league {
                reason = "Mac 可以保管密钥，但这份国服防护还需要独立的 Windows 电脑签发。建议直接在那台 Windows 电脑上接收本次委托。"
            } else {
                reason = "保管密钥将加密保存在这台 Mac。朋友锁定后，只有原密钥签发的许可才能解锁。请另做离线备份。"
            }
            let verb = request.release ? "同意解锁" : "同意保管"
            guard confirm("\(peer.alias) · \(request.label)",reason,verb) else { return }
            if request.release && !request.trial && held == nil {
                guard let source = FilePanels.open("选择这次委托的原保管密钥",ext:"pkey") else { return }
                imported = source
            }
        }
        run { client in
            try await client.respond(item.id,approve:approve,imported:imported)
            self.inform(!approve ? "已拒绝申请" : request.release ? "已同意解锁，许可将自动发送。" : "已保存密钥，回执将自动发送。")
        }
    }
    func give(_ item: HeldItem) {
        let detail = item.protected ? "将发送解锁许可和配套恢复包。" : "许可送达后，朋友的设备可以恢复启动这个程序。"
        guard confirm("同意「\(item.alias)」解锁 \(item.label)？",detail,"同意解锁") else { return }
        run { client in
            try await client.give(item.id)
            self.inform("已同意解锁，许可将自动发送。")
        }
    }
    func attach(_ item: HeldItem, recovery: Bool) {
        guard let input = FilePanels.open(recovery ? "选择签发时留存的恢复包" : "选择原保管密钥",
                                          ext:recovery ? "plrestore" : "pkey") else { return }
        run { client in
            try await client.attach(item.id,file:input,recovery:recovery)
            self.inform("核验通过，文件已加密保存。")
        }
    }
    func backup(_ item: HeldItem, recovery: Bool) {
        let name = "Keep-" + item.delegation.short
        guard let output = FilePanels.save("只供保管人保存，请勿提前发给朋友",name:name,ext:recovery ? "plrestore" : "pkey") else { return }
        run { client in
            try await client.backup(item.id,to:output,recovery:recovery)
            self.inform("已保存备份，请妥善保管。")
        }
    }
    func openOffline() {
        guard let url = FilePanels.open("打开朋友交给你的保管密钥",ext:"pkey") else { return }
        do { offline = try OfflineDocuments(file:url) } catch { showError(error) }
    }
    func attachOffline(_ document: OfflineDocuments) {
        guard let path = FilePanels.open("选择配套的恢复包",ext:"plrestore") else { return }
        do { offline = try document.attaching(path) } catch { showError(error) }
    }
    func sign(_ document: OfflineDocuments, release: Bool) {
        let both = document.needsRecovery && release
        let ext = !release ? "receipt" : both ? "plrestore" : "release"
        if release {
            let info = both ? "将一起导出同名的 .release 和 .plrestore 文件，请把两份都发给朋友。" : "收到签名许可后，朋友即可恢复程序。"
            guard confirm("同意朋友解锁「\(document.request.label)」？",info,"导出解锁文件") else { return }
        }
        guard let file = FilePanels.save(release ? "导出解锁文件" : "导出保管回执",
                                         name:document.request.id.short,ext:ext) else { return }
        do {
            try document.export(release:release,to:file)
            inform(both ? "已导出同名的 .release 和 .plrestore，请一起发给朋友。" : "已导出 " + file.lastPathComponent)
        } catch { showError(error) }
    }
}

struct FriendsView: View {
    @EnvironmentObject var model: DesktopModel
    @State private var showHistory = false
    private var active: [HeldItem] { model.data.held.filter { ![.released,.revoked].contains($0.phase) } }
    private var history: [HeldItem] { model.data.held.filter { [.released,.revoked].contains($0.phase) } }
    var body: some View {
        HStack {
            Text("朋友的委托").font(.system(size:17,weight:.semibold)).foregroundStyle(Color.ink)
            Spacer()
            if model.pending > 0 || !active.isEmpty || model.offline != nil {
                Button { model.openOffline() } label: { Label(model.offline == nil ? "打开离线密钥" : "更换离线密钥",systemImage:"folder") }
                    .buttonStyle(.plain).foregroundStyle(Color.pine)
            }
        }.frame(height:28)
        if let offline = model.offline { OfflineCard(document:offline) }
        if model.data.incoming.isEmpty && active.isEmpty && model.offline == nil {
            Banner(badge:model.status,title:"暂时没有待办",detail:"收到朋友的委托和解锁申请后，会在这里提醒你。",
                   symbol:"bell",success:model.online)
            Card {
                ActionRow(icon:"person.badge.plus",heading:"与朋友配对",detail:"生成配对码，或输入朋友发来的配对码。") {
                    ActionButton("朋友设备","person.2") { model.devices = true }
                }
                DividerLine()
                ActionRow(icon:"key",heading:"朋友发来了密钥文件",detail:"打开 .pkey，签发保管回执或解锁许可。") {
                    ActionButton("打开密钥","folder",primary:false) { model.openOffline() }
                }
            }
        }
        if model.pending > 0 {
            ForEach(model.data.incoming) { item in RequestCard(item:item) }
        }
        if !active.isEmpty {
            Text("正在保管 · \(active.count)").font(.system(size:15,weight:.semibold)).foregroundStyle(Color.ink)
            ForEach(active) { item in CustodyCard(item:item) }
        }
        if !history.isEmpty {
            DisclosureGroup("以往委托 · \(history.count)",isExpanded:$showHistory) {
                VStack(spacing:9) { ForEach(history) { item in CustodyCard(item:item) } }.padding(.top,10)
            }.foregroundStyle(Color.muted)
        }
        Hint(symbol:"lock.shield",text:"保管密钥只留在本机。更换设备前，请先备份密钥和已关联的恢复包。")
    }
}

private struct RequestCard: View {
    @EnvironmentObject var model: DesktopModel
    let item: RequestItem
    var body: some View {
        if let request = item.request, let friend = model.data.contact(item.link) {
            let action = request.release ? "申请解锁" : "请你保管"
            let held = model.data.held(for:item)
            Card {
                ActionRow(icon:request.release ? "lock.open" : "person.crop.circle.badge.plus",
                          heading:friend.alias + " " + action,detail:request.label + "  ·  " + request.id.short) {
                    ActionButton("拒绝","xmark",primary:false) { model.answer(item,approve:false) }
                    if let held, request.release && !held.hasKey {
                        ActionButton("关联密钥","key") { model.attach(held,recovery:false) }
                    } else if let held, request.release && (held.protected || request.label == PactRequest.league) && !held.hasRecovery {
                        ActionButton("关联恢复包","link") { model.attach(held,recovery:true) }
                    } else {
                        ActionButton(request.release ? "同意解锁" : "同意保管","checkmark") { model.answer(item,approve:true) }
                    }
                }
            }
        }
    }
}

private struct CustodyCard: View {
    @EnvironmentObject var model: DesktopModel
    let item: HeldItem
    var body: some View {
        let needsArchive = (item.protected || item.label == PactRequest.league) && !item.hasRecovery
        let needsAction = item.phase == .locked || item.phase == .sent
        let request = model.data.incoming.contains { model.data.held(for:$0)?.id == item.id }
        Card {
            ActionRow(icon:"key",heading:item.label,
                      detail:"\(item.alias)  ·  \(item.delegation.short)  ·  \(item.phase.title)") {
                if !request && needsAction {
                    if !item.hasKey {
                        ActionButton("关联密钥","key") { model.attach(item,recovery:false) }
                    } else if needsArchive {
                        ActionButton("关联恢复包","link") { model.attach(item,recovery:true) }
                    } else {
                        ActionButton(item.phase == .sent ? "重新发送" : "同意解锁","lock.open",primary:item.phase == .locked) {
                            model.give(item)
                        }
                    }
                }
                if item.hasKey || item.hasRecovery {
                    Menu {
                        if item.hasKey { Button("备份保管密钥…") { model.backup(item,recovery:false) } }
                        if item.hasRecovery { Button("备份恢复包…") { model.backup(item,recovery:true) } }
                        if needsArchive { Button("关联恢复包…") { model.attach(item,recovery:true) } }
                    } label: { Image(systemName:"ellipsis.circle").font(.system(size:17)) }
                        .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
                        .accessibilityLabel("备份和关联文件")
                }
            }
            if item.needsWindows && !item.hasRecovery && item.phase == .waiting {
                Hint(symbol:"desktopcomputer",text:"国服英雄联盟的签名防护仍需在另一台 Windows 电脑上签发。Mac 可以保管已有恢复包。",warning:true)
                    .padding(.bottom,17)
            }
        }
    }
}

private struct OfflineCard: View {
    @EnvironmentObject var model: DesktopModel
    let document: OfflineDocuments
    var body: some View {
        Card {
            HStack {
                Text(document.request.label + "  ·  " + document.request.id.short)
                    .font(.system(size:16,weight:.semibold)).foregroundStyle(Color.ink).truncationMode(.middle).lineLimit(1)
                Spacer()
                Button("关闭密钥") { model.offline = nil }.buttonStyle(.plain).foregroundStyle(Color.muted)
            }.padding(.vertical,18)
            DividerLine()
            ActionRow(icon:"doc.badge.checkmark",heading:"确认收到密钥",detail:"回执只允许对方开始锁定。") {
                ActionButton("生成保管回执","doc",primary:false) { model.sign(document,release:false) }
            }
            DividerLine()
            if document.needsRecovery && document.recovery == nil {
                ActionRow(icon:"shield",heading:"需要配套恢复包",detail:"请选择 Windows 签发时留存的 .plrestore。") {
                    ActionButton("关联恢复包","link") { model.attachOffline(document) }
                }
            } else {
                ActionRow(icon:"lock.open",heading:"同意朋友解锁",
                          detail:document.needsRecovery ? "一起导出解锁许可和配套恢复包。" : "将签名许可交给朋友即可解锁。") {
                    ActionButton("导出解锁文件","square.and.arrow.up") { model.sign(document,release:true) }
                }
            }
        }
    }
}
