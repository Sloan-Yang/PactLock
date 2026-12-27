import SwiftUI

extension DesktopModel {
    func chooseApplication() {
        guard let choice = FilePanels.open("选择要锁定的应用",ext:"app") else { return }
        page = .local
        run { client in self.selected = try await client.select(choice) }
    }
    func cancel(_ record: MacRecord) {
        let prompt = "将移除这次未完成的委托。应用仍可启动，已导出的密钥文件会保留。朋友已收到的旧申请无法撤回，之后发来的回执将失效。"
        guard confirm("取消「\(record.label)」的锁定流程？",prompt,"取消锁定") else { return }
        run { client in
            try await client.cancel(record.id)
            self.inform("已取消「\(record.label)」的锁定流程")
        }
    }
    func export(_ record: MacRecord) {
        guard let file = FilePanels.save("交给朋友保存的密钥",name:record.id.short,ext:"pkey") else { return }
        run { client in
            try await client.exportKey(record.id,to:file)
            self.inform("密钥已保存，请交给朋友后移走本机副本。")
        }
    }
    func regenerate(_ record: MacRecord) {
        guard confirm("重新生成密钥？","原回执和密钥将无法用于新委托。已经导出的文件会保留。","重新生成") else { return }
        let name = "PactLock-" + String(UUID().uuidString.prefix(8))
        guard let file = FilePanels.save("另存为新密钥",name:name,ext:"pkey") else { return }
        run { client in
            self.selected = try await client.startOver(record.id,exportTo:file)
            self.inform("已重新生成，请把新密钥交给朋友。")
        }
    }
    func protectCopies(_ record: MacRecord) {
        guard confirm("启用副本防护？",copyTerms,"启用防护") else { return }
        run { client in
            try await client.protectCopies(record.id)
            self.enableCopyStartup()
        }
    }
    var copyTerms: String {
        "请先退出应用和副本。PactLock 会尝试添加登录项，在菜单栏运行时关闭匹配的副本和重装版本，可能中断尚未保存的工作。完全退出后只保留原件限制。"
    }
    func finishRemoved(_ record: MacRecord) {
        guard confirm("原件已移走或被替换", "请确认旧应用已卸载。结束委托将停止副本防护，不会更改新文件的权限。如需恢复原件权限，请先把原件放回原位置，再继续解锁。","结束委托") else { return }
        run { client in
            try await client.finishRemoved(record.id)
            self.inform("已结束委托，未修改其他文件。")
        }
    }
    func apply(_ record: MacRecord, release: Bool, file: Bool = false) {
        var source: URL?
        if file {
            guard let input = FilePanels.open(release ? "选择解锁许可" : "选择保管回执",ext:release ? "release" : "receipt") else { return }
            source = input
        }
        if !release {
            let warning = copyTerms + "\n\n锁定后不能取消或换密钥，只有原保管人签发的许可才能恢复启动。"
            guard confirm("锁定「\(record.label)」？",warning,"确认锁定") else { return }
        }
        run { client in
            if let source { try await client.importFile(record.id,file:source) }
            else { try await client.apply(record.id,release:release) }
            self.inform("「\(record.label)」" + (release ? "已解锁" : "已锁定"))
            if !release { self.enableCopyStartup(); self.reportUsage(locked:true); self.inviteStar() }
        }
    }
}

struct LocalView: View {
    @EnvironmentObject var model: DesktopModel
    var body: some View {
        if model.data.invalid > 0 {
            Hint(symbol:"exclamationmark.triangle",text:"有 \(model.data.invalid) 份记录无法核验。原文件已保留，请核对后再添加应用。",warning:true)
        }
        HStack {
            Text("本机应用").font(.system(size:17,weight:.semibold)).foregroundStyle(Color.ink)
            if !model.data.records.isEmpty {
                Picker("切换应用",selection:$model.selected) {
                    ForEach(model.data.records) { item in
                        Text(item.label + "  ·  " + item.phase.title).tag(item.id)
                    }
                }.labelsHidden().frame(maxWidth:265)
            }
            Spacer()
            if model.current != nil {
                Button { model.chooseApplication() } label: { Label("添加应用",systemImage:"plus") }
                    .buttonStyle(.plain).foregroundStyle(Color.pine)
            }
        }.frame(height:28)
        if let item = model.current {
            let pending = model.data.outgoing[item.id]
            let cancel: (() -> Void)? = item.phase.cancellable ? { model.cancel(item) } : nil
            Banner(badge:badge(item,pending),title:item.label,detail:item.target.bundle,symbol:"app",
                   success:item.phase == .locked,cancel:cancel)
            Card {
                switch item.phase {
                case .draft:
                    if let pending { waiting(item,pending,release:false) }
                    else {
                        ActionRow(icon:"person.2",heading:"交给朋友保管",detail:sendHint(item)) {
                            RecipientButton(item:item,release:false)
                        }
                        DividerLine()
                        ActionRow(icon:"doc.badge.plus",heading:"用文件交接",detail:"朋友不方便联网时，可以将密钥另存为 .pkey 文件。") {
                            ActionButton("生成锁定密钥","key",primary:false) { model.export(item) }
                        }
                    }
                case .offline:
                    ActionRow(icon:"key",heading:"锁定密钥已生成",detail:"交给朋友并移走本机副本。如果误删了，仍可重新生成。") {
                        ActionButton("重新生成密钥","arrow.counterclockwise",primary:false) { model.regenerate(item) }
                    }
                    DividerLine()
                    ActionRow(icon:"envelope.open",heading:"收到回执后锁定",detail:"选择朋友返回的 .receipt 文件，核验通过后锁定。") {
                        ActionButton("导入回执并锁定","lock") { model.apply(item,release:false,file:true) }
                    }
                case .ready,.locking:
                    let keeper = model.data.assigned(item)?.alias ?? "朋友"
                    ActionRow(icon:"checkmark.shield",heading:item.phase == .ready ? "已核验保管回执" : "继续上次锁定",
                              detail:"\(keeper) 已接收委托。请先退出目标应用，再确认锁定。") {
                        ActionButton(item.phase == .locking ? "继续锁定" : "确认锁定","lock") { model.apply(item,release:false) }
                    }
                    if item.exportFile != nil && item.phase == .ready {
                        DividerLine()
                        ActionRow(icon:"key",heading:"更换离线密钥",detail:"更换后需要重新取得回执。") {
                            ActionButton("重新生成密钥","arrow.counterclockwise",primary:false) { model.regenerate(item) }
                        }
                    }
                case .locked:
                    if !item.guarding {
                        ActionRow(icon:"shield",heading:"旧委托仅限制原件",detail:"继续保留本次委托，为同一应用增加副本防护。") {
                            ActionButton("启用副本防护","shield",primary:false) { model.protectCopies(item) }
                        }
                        DividerLine()
                    }
                    if let pending { waiting(item,pending,release:true) }
                    else {
                        ActionRow(icon:"lock.shield",heading:"需要原保管人同意",detail:unlockHint(item)) {
                            RecipientButton(item:item,release:true)
                        }
                    }
                    DividerLine()
                    ActionRow(icon:"doc.badge.arrow.up",heading:"已有解锁许可",detail:"导入保管人签发的 .release 文件，核验通过后立即恢复。") {
                        ActionButton("导入许可","square.and.arrow.down",primary:false) { model.apply(item,release:true,file:true) }
                    }
                case .permitted,.unlocking:
                    if item.target.originalRemoved {
                        ActionRow(icon:"lock.open",heading:"原件已移走或被替换",detail:"已核验许可。可放回原件后继续，或在卸载后结束委托。") {
                            ActionButton("结束委托","checkmark") { model.finishRemoved(item) }
                        }
                    } else {
                        ActionRow(icon:"lock.open",heading:"已收到解锁许可",detail:"签名已核验。请确认应用仍在原位置，再继续。") {
                            ActionButton("继续解锁","lock.open") { model.apply(item,release:true) }
                        }
                    }
                }
            }
        } else {
            Banner(badge:"尚未锁定",title:"选择要暂停使用的应用",detail:"由你选择应用，由朋友保管解锁权限。",symbol:"lock.shield")
            Card {
                ActionRow(icon:"app.badge",heading:"选择本机应用",detail:"从「应用程序」或个人目录选择一个你拥有的 .app。") {
                    ActionButton("选择应用","plus") { model.chooseApplication() }
                }
                DividerLine()
                ActionRow(icon:"person.2",heading:model.data.contacts.isEmpty ? "与朋友配对" : "已配对 \(model.data.contacts.count) 台设备",
                          detail:"配对一次就能重复委托。先做一次测试也可以，不会锁定真实应用。") {
                    ActionButton(model.data.contacts.isEmpty ? "添加朋友" : "管理设备","person.badge.plus",primary:false) { model.devices = true }
                }
            }
        }
        if !model.copyStartupHint.isEmpty {
            Hint(symbol:"exclamationmark.triangle",text:model.copyStartupHint,warning:true)
        }
        Hint(symbol:"checkmark.shield",text:"原件限制在退出后仍有效。请保留原件，保持 PactLock 在菜单栏运行，以关闭匹配的副本和重装版本。")
    }

    private func badge(_ item: MacRecord,_ sent: RequestItem?) -> String {
        if item.phase == .locked { return item.phase.title }
        if let sent { return model.data.queued.contains(sent.id) ? "等待发送" : "等待朋友回执" }
        return item.phase.title
    }
    private func sendHint(_ item: MacRecord) -> String {
        if let alias = model.data.denied[item.id] { return alias + " 拒绝了保管申请。你可以重新选择朋友。" }
        return model.data.contacts.isEmpty ? "先完成配对，再向朋友发送保管申请。" : "对方同意后会自动回传签名回执，私钥留在对方设备上。"
    }
    private func unlockHint(_ item: MacRecord) -> String {
        if let alias = model.data.denied[item.id] { return alias + " 拒绝了解锁申请，锁定仍然生效。" }
        if let friend = model.data.assigned(item) { return "向「\(friend.alias)」申请解锁。对方同意后，本机会自动核验并恢复启动。" }
        if item.keeper != nil { return "请与原设备重新配对，或向保管人索取签名解锁许可。" }
        return "可以向已配对的原保管人申请，或使用离线文件。"
    }
    private func waiting(_ item: MacRecord,_ sent: RequestItem,release: Bool) -> some View {
        let peer = model.data.contact(sent.link)?.alias ?? "朋友"
        let queued = model.data.queued.contains(sent.id)
        return ActionRow(icon:"clock",heading:queued ? "等待发送给「\(peer)」" : "等待「\(peer)」确认",
                         detail:queued ? "请求已保存在本机，联网后自动发送。" :
                            (release ? "收到原保管人签发的许可后会自动恢复启动。" : "朋友同意后，回执会直接出现在这里。")) {
            if release {
                ActionButton("停止等待","xmark",primary:false) { model.run { try await $0.stopWaiting(item.id) } }
            } else {
                ActionButton("更换朋友","arrow.triangle.2.circlepath",primary:false) {
                    if model.confirm("更换朋友？","旧申请的回执将失效。你可以重新选择一位朋友。","继续") {
                        model.run { client in model.selected = try await client.startOver(item.id) }
                    }
                }
            }
        }
    }
}

private struct RecipientButton: View {
    @EnvironmentObject var model: DesktopModel
    let item: MacRecord
    let release: Bool
    var body: some View {
        let friends = model.data.contacts.filter { item.keeper == nil || item.keeper == $0.peer }
        let verb = release ? "申请解锁" : "发送保管申请"
        let symbol = release ? "lock.open" : "paperplane"
        if friends.isEmpty {
            ActionButton("与朋友配对","person.badge.plus") { model.devices = true }
        } else if let friend = friends.first, friends.count == 1 {
            ActionButton(verb,symbol) { send(friend) }
        } else {
            Menu {
                ForEach(friends) { friend in
                    Button(friend.alias + " · " + friend.peer.short) { send(friend) }
                }
            } label: { Label("选择朋友",systemImage:"person.2") }.fixedSize().controlSize(.large)
        }
    }
    private func send(_ friend: Contact) {
        let title = release ? "向「\(friend.alias)」申请解锁？" : "委托给「\(friend.alias)」？"
        let text = release ? "同意后，原保管人的签名许可会自动发回这台 Mac。" : "朋友将看到应用名称「\(item.label)」。收到回执后，你仍需在本机确认锁定。"
        guard model.confirm(title,text,"发送申请") else { return }
        model.run { try await $0.send(item.id,to:friend.id) }
    }
}
