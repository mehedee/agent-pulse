import AppKit
import ServiceManagement
import SwiftUI
import UserNotifications

enum SettingsTab: String, CaseIterable {
    case appearance="Appearance", general="General", accounts="Providers", notifications="Alerts"
    case schedule="Schedule", health="Diagnostics", updates="Updates"

    var icon:String {
        switch self {
        case .appearance:return "macwindow"
        case .general:return "slider.horizontal.3"
        case .accounts:return "person.crop.circle"
        case .notifications:return "bell"
        case .schedule:return "clock"
        case .health:return "waveform.path.ecg"
        case .updates:return "arrow.down.circle"
        }
    }
}

struct SettingsView: View {
    @ObservedObject var model:Model
    @State var tab:SettingsTab
    @Environment(\.colorScheme) private var scheme
    @State private var loginState=SMAppService.mainApp.status
    @State private var loginNotice=""
    @State private var editingRule:QuotaRule?
    @State private var permission:UNAuthorizationStatus?
    private var accent:Color {Color(hex:scheme == .light ? 0x1E4C98 : 0xA4C3FF)}
    private var surface:Color {Color(hex:scheme == .light ? 0xF9FAFC : 0x111418)}
    private var sidebar:Color {Color(hex:scheme == .light ? 0xEFF2F6 : 0x15191E)}

    var body:some View {
        HStack(spacing:0){
            VStack(alignment:.leading,spacing:4){
                ForEach(SettingsTab.allCases,id:\.self){item in
                    if item == .health {Divider().padding(.vertical,6)}
                    Button{tab=item} label:{
                        Label(item.rawValue,systemImage:item.icon)
                            .font(model.options.font(12,weight:tab==item ? .semibold : .regular))
                            .frame(maxWidth:.infinity,alignment:.leading)
                            .padding(.vertical,7).padding(.horizontal,9)
                            .foregroundStyle(tab==item ? accent : Color.primary)
                            .background(tab==item ? accent.opacity(0.16) : Color.clear,in:RoundedRectangle(cornerRadius:6))
                            .contentShape(Rectangle())
                    }.buttonStyle(.plain)
                     .accessibilityAddTraits(tab==item ? [.isSelected] : [])
                }
                Spacer(minLength:0)
            }.padding(10).frame(width:154).frame(maxHeight:.infinity).background(sidebar)
            Divider()
            VStack(alignment:.leading,spacing:0){
                Text(tab.rawValue).font(model.options.font(24,weight:.semibold))
                    .padding(.horizontal,19).padding(.top,14).padding(.bottom,6)
                    .accessibilityAddTraits(.isHeader)
                content.scrollContentBackground(.hidden).frame(maxWidth:.infinity,maxHeight:.infinity)
            }.background(surface)
        }
        .font(model.options.font(13)).tint(accent)
        .onReceive(NotificationCenter.default.publisher(for:NSApplication.didBecomeActiveNotification)){_ in
            loginState=SMAppService.mainApp.status;readPermission()
        }
        .onAppear(perform:readPermission)
        .sheet(item:$editingRule){rule in
            QuotaRuleEditor(rule:rule) {value in
                model.save {o in
                    var rules=o.ruleOptions.rules ?? []
                    if let index=rules.firstIndex(where:{$0.id==value.id}) {rules[index]=value}
                    else if rules.count<24 {rules.append(value)}
                    o.ruleOptions.rules=rules
                }
                place()
            }
        }
    }

    private func readPermission() {
        UNUserNotificationCenter.current().getNotificationSettings{s in DispatchQueue.main.async {permission=s.authorizationStatus}}
    }

    @ViewBuilder private var content:some View {
        switch tab {
        case .appearance: appearance
        case .general: general
        case .accounts: accounts
        case .notifications: notifications
        case .schedule: schedule
        case .health: health
        case .updates: updates
        }
    }

    private func setting<T>(_ path:WritableKeyPath<Options,T>) -> Binding<T> {
        Binding(get:{model.options[keyPath:path]},set:{value in
            model.save{$0[keyPath:path]=value}
        })
    }

    private func appearanceSetting<T>(_ path:WritableKeyPath<Options,T>) -> Binding<T> {
        Binding(get:{model.options[keyPath:path]},set:{value in
            model.save{$0[keyPath:path]=value}
            // NSStatusItem fits its hosted content once SwiftUI has applied the new preferences.
            DispatchQueue.main.async {place()}
        })
    }

    private func choice(_ path:WritableKeyPath<Options,String?>,_ fallback:String) -> Binding<String> {
        let saved=appearanceSetting(path)
        return Binding(get:{saved.wrappedValue ?? fallback},set:{saved.wrappedValue=$0})
    }
    // How a provider is marked on the bar: the logo, the name or both.
    private var mark:Binding<String> {
        Binding(get:{let w=model.options.widget;return !w.names ? "logo" : w.hideLogo ? "name" : "both"},set:{value in
            model.save{$0.widget.names=value != "logo";$0.widget.hideLogo=value=="name"}
            DispatchQueue.main.async {place()}
        })
    }
    private var lineBars:Binding<String> {
        Binding(get:{model.options.showBars ? model.options.widget.lineBars ?? "inline" : "off"},set:{value in
            model.save{$0.showBars=value != "off";if value != "off" {$0.widget.lineBars=value}}
            DispatchQueue.main.async {place()}
        })
    }
    private var sizeLimit:CGFloat {
        guard model.placement != .floating,let screen=dockScreen() else {return 112}
        return dockHeightLimit(screen:screen.frame,visible:screen.visibleFrame)
    }
    private var preview:some View {
        VStack(spacing:6) {
            if model.placement == .menuBar {
                MenuStrip(model:model).padding(.horizontal,8).frame(height:26).background(.bar,in:RoundedRectangle(cornerRadius:6))
            } else {
                // The same steps the bar itself takes when space is tight.
                ViewThatFits(in:.horizontal) {
                    ForEach(0..<BarStrip.details,id:\.self){BarStrip(model:model,height:min(sizeLimit,CGFloat(model.options.widget.maxHeight)),detail:$0).modifier(Glass())}
                }
            }
            Text("Live preview").font(.caption).foregroundStyle(.secondary)
        }.frame(maxWidth:.infinity).padding(.vertical,10).padding(.horizontal,19)
         .background(Color.primary.opacity(0.04)).accessibilityElement(children:.combine)
    }
    private var appearance:some View {
        VStack(spacing:0) {
            preview
            Divider()
            Form {
                Section("Placement") {
                    Picker("Position",selection:Binding(get:{model.placement},set:{setPlacement($0)})){
                        ForEach(Placement.allCases,id:\.self){Text($0.rawValue).tag($0)}
                    }
                    if model.placement == .menuBar {
                        Picker("Menu bar layout",selection:choice(\.widget.menuStyle,"stacked")) {
                            Text("Both, 5-hour over weekly").tag("stacked");Text("Both, 5-hour only").tag("five");Text("Lowest provider only").tag("lowest")
                        }
                    } else {
                        let limit=Double(sizeLimit)
                        LabeledContent("Size") {
                            Slider(value:Binding(get:{min(limit,Double(model.options.widget.maxHeight))},set:{value in
                                model.save{$0.widget.maxHeight=Int(value)}
                                if model.placement == .floating {model.resize(CGSize(width:model.size.width,height:CGFloat(Int(value))),save:true)} else {place()}
                            }),in:24...limit).frame(width:170).accessibilityLabel("Bar size")
                            Text("\(min(Int(limit),model.options.widget.maxHeight)) pt").monospacedDigit().frame(width:46,alignment:.trailing)
                        }
                        if model.placement != .floating && model.options.widget.maxHeight>=Int(limit) {
                            Text("Limited by your Dock size. A larger Dock allows a larger bar.").font(.caption).foregroundStyle(.secondary)
                        }
                    }
                    if model.placement == .floating {
                        LabeledContent("Width") {
                            Slider(value:Binding(get:{Double(model.size.width)},set:{model.resize(CGSize(width:CGFloat($0),height:model.size.height),save:true)}),
                                   in:220...720).frame(width:170).accessibilityLabel("Bar width")
                            Text("\(Int(model.size.width)) pt").monospacedDigit().frame(width:46,alignment:.trailing)
                        }
                        Toggle("Always on top",isOn:appearanceSetting(\.widget.topmost))
                        Toggle("Lock position and size",isOn:appearanceSetting(\.widget.locked))
                        Button("Reset position"){model.floatingOrigin=nil;model.saveFloatingPosition();place()}
                    }
                    if model.placement != .menuBar {Toggle("Show details on hover",isOn:appearanceSetting(\.widget.hover))}
                }
                if model.placement != .menuBar {
                    Section("Layout") {
                        Picker("Style",selection:choice(\.widget.layout,"window")) {
                            Text("One row per window").tag("window");Text("Large percentage").tag("headline")
                        }
                        Picker("Line bars",selection:lineBars) {
                            if model.options.widget.layout != "headline" || lineBars.wrappedValue=="inline" {Text("Beside the numbers").tag("inline")}
                            Text("Top and bottom edges").tag("edge");Text("Off").tag("off")
                        }
                        if model.options.widget.layout=="headline" && lineBars.wrappedValue=="inline" {
                            Text("Large percentage has no room for bars beside the numbers. Choose the edges to see them.").font(.caption).foregroundStyle(.secondary)
                        }
                        Picker("Provider label",selection:mark) {
                            Text("Logo").tag("logo");Text("Name").tag("name");Text("Logo and name").tag("both")
                        }
                    }
                    Section("Show") {
                        Toggle("Weekly allowance",isOn:appearanceSetting(\.widget.weekly))
                        Toggle("Time until reset",isOn:appearanceSetting(\.widget.countdown))
                        Toggle("Reset clock time",isOn:appearanceSetting(\.showReset))
                        Toggle("Warning icon",isOn:appearanceSetting(\.widget.indicator))
                        Toggle("Warn when pace is too high",isOn:appearanceSetting(\.showPace))
                    }
                }
                Section("Numbers and order") {
                    Picker("Percentages show",selection:Binding(get:{model.options.widget.showUsed==true},set:{appearanceSetting(\.widget.showUsed).wrappedValue=$0})) {
                        Text("Allowance left").tag(false);Text("Allowance used").tag(true)
                    }
                    Picker("Clock",selection:appearanceSetting(\.widget.clock12)) {Text("24-hour").tag(false);Text("12-hour").tag(true)}
                    Picker("Provider order",selection:choice(\.widget.order,"codex")) {
                        Text("Codex first").tag("codex");Text("Claude first").tag("claude");Text("Lowest allowance first").tag("lowest")
                    }
                }
                Section("Text and theme") {
                    Picker("Theme",selection:appearanceSetting(\.widget.theme)) {
                        Text("System").tag("system");Text("Light").tag("light");Text("Dark").tag("dark")
                    }
                    Picker("Font",selection:appearanceSetting(\.fontFamily)) {
                        Text("System default").tag("")
                        let families=NSFontManager.shared.availableFontFamilies.sorted()
                        if !model.options.fontFamily.isEmpty && !families.contains(model.options.fontFamily) {
                            Text("System default (saved font unavailable)").tag(model.options.fontFamily)
                        }
                        ForEach(families,id:\.self){Text($0).tag($0)}
                    }
                    LabeledContent("Text size") {
                        // No step, which would draw 35 tick marks.
                        Slider(value:Binding(get:{Double(model.options.fontScale)},set:{appearanceSetting(\.fontScale).wrappedValue=Int($0)}),
                               in:85...120).frame(width:170).accessibilityLabel("Text size percentage")
                        Text("\(model.options.fontScale)%").monospacedDigit().frame(width:46,alignment:.trailing)
                    }
                }
            }.formStyle(.grouped)
        }
    }

    private var general:some View {
        Form {
            Section("Startup"){
                Toggle("Start at login",isOn:Binding(get:{loginState == .enabled || loginState == .requiresApproval},set:setLogin))
                    .disabled(loginState == .notFound)
                if loginState == .requiresApproval {
                    Button("Open Login Items"){SMAppService.openSystemSettingsLoginItems()}
                }
                if !loginNotice.isEmpty {Text(loginNotice).foregroundStyle(.secondary)}
            }
            Section("Usage refresh"){
                Picker("Codex refresh interval",selection:Binding(get:{model.options.refreshMinutes},set:{value in
                    model.save{$0.refreshMinutes=value};model.next=0
                })){
                    ForEach([1,5,10,15],id:\.self){Text("\($0) min").tag($0)}
                }
                Text("Claude refreshes every 3 minutes.").foregroundStyle(.secondary)
            }
            Section("Claude sign-in") {
                Toggle("Renew an expired sign-in automatically",isOn:setting(\.renewClaude))
                Text("Sends one small message through Claude Code, only while a 5-hour window is already running. Otherwise AgentPulse shows a Renew sign-in button.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }.formStyle(.grouped)
    }

    // macOS owns the login-item state. Registration only follows an explicit toggle.
    private func setLogin(_ enabled:Bool){
        let service=SMAppService.mainApp
        do {
            if enabled {try service.register()} else {try service.unregister()}
            loginNotice=""
        } catch {
            loginNotice=error.localizedDescription
        }
        loginState=service.status
        if loginState == .requiresApproval {loginNotice="Allow AgentPulse in System Settings → Login Items."}
    }

    private var accounts:some View {
        Form {
            Section("Monitored profile"){
                LabeledContent("Profile",value:profile==0 ? "Default" : "Profile \(profile)")
                Text("AgentPulse uses the existing Codex and Claude CLI sessions.").foregroundStyle(.secondary)
            }
            ForEach(0..<2,id:\.self){j in
                Section(names[j]){
                    LabeledContent("Command-line tool",value:tool(j==0 ? "codex" : "claude") == nil ? "Not found" : "Available")
                    if model.options.connected(j) {
                        LabeledContent("Status",value:reading(j))
                        Toggle("Show on bar",isOn:appearanceSetting(j==0 ? \.showCodex : \.showClaude))
                        HStack {
                            Button(model.options.paused(j) ? "Resume" : "Pause"){model.changeProvider(j,paused:!model.options.paused(j))}
                            Button("Test connection"){model.notice="";model.refreshNow()}.disabled(model.options.paused(j))
                            if j==1,model.claudeStatus?.outcome == .expired {Button(model.renewing ? "Renewing…" : "Renew sign-in"){model.renewClaude()}.disabled(model.renewing)}
                            Button("Remove provider…"){removeProvider(j)}
                        }
                    } else {
                        Button("Add "+names[j]){model.changeProvider(j,connected:true,paused:false)}
                    }
                }
            }
            if !model.notice.isEmpty {Text(model.notice).foregroundStyle(.secondary)}
        }.formStyle(.grouped)
    }
    private func removeProvider(_ j:Int) {
        let alert=NSAlert()
        alert.messageText="Remove "+names[j]+" from AgentPulse?"
        alert.informativeText="Monitoring and its schedule will stop. Your CLI sign-in and files will be kept."
        alert.addButton(withTitle:"Remove");alert.addButton(withTitle:"Cancel")
        if alert.runModal() == .alertFirstButtonReturn {model.changeProvider(j,connected:false)}
    }

    private var notifications:some View {
        Form {
            Section("Usage alerts"){
                Toggle("Desktop notifications",isOn:setting(\.alerts))
                LabeledContent("Permission") {
                    Text(permission == .authorized || permission == .provisional ? "Allowed" : permission == .denied ? "Blocked in System Settings" : "Not requested")
                    if permission == .notDetermined {
                        Button("Allow…"){UNUserNotificationCenter.current().requestAuthorization(options:[.alert,.sound]){_,_ in readPermission()}}
                    } else if permission == .denied {
                        Button("Open Settings"){NSWorkspace.shared.open(URL(string:"x-apple.systempreferences:com.apple.Notifications-Settings.extension")!)}
                    }
                }
                Stepper(value:setting(\.lowThreshold),in:1...99) {LabeledContent("Low allowance",value:"\(model.options.lowThreshold)% left")}
                Text("Used for the warning color, the warning icon, the background and the default alert.").font(.caption).foregroundStyle(.secondary)
                Picker("Low allowance background",selection:appearanceSetting(\.widget.fill)) {
                    Text("Off").tag("off");Text("Steady").tag("steady");Text("Pulse, then steady").tag("pulse")
                }
                Button("Preview notification"){model.deliver(0,"Sample · five-hour allowance is low",identifier:"preview-alert-\(timestamp())")}
            }
            Section("Alert rules") {
                if let rules=model.options.ruleOptions.rules {
                    ForEach(rules){rule in
                        LabeledContent(rule.name) {
                            Toggle("Enabled",isOn:Binding(get:{rule.enabled},set:{enabled in
                                model.save{o in if let i=o.ruleOptions.rules?.firstIndex(where:{$0.id==rule.id}) {o.ruleOptions.rules?[i].enabled=enabled}}
                            })).toggleStyle(.switch)
                            Button("Edit"){editingRule=rule}
                            Button("Delete"){model.save{$0.ruleOptions.rules?.removeAll(where:{$0.id==rule.id})}}
                        }
                    }
                    if rules.count<24 {Button("Add rule"){editingRule=QuotaRule()}}
                } else {
                    Button("Customize rules"){model.save{$0.ruleOptions.rules=RuleOptions.defaultRules($0.lowThreshold)}}
                }
            }
            Section("Quiet hours") {
                Toggle("Quiet hours",isOn:setting(\.ruleOptions.quiet))
                if model.options.ruleOptions.quiet {
                    DatePicker("From",selection:timeOfDay(\.ruleOptions.quietStart),displayedComponents:.hourAndMinute)
                    DatePicker("Until",selection:timeOfDay(\.ruleOptions.quietEnd),displayedComponents:.hourAndMinute)
                }
                Stepper(value:setting(\.ruleOptions.cooldown),in:0...120) {LabeledContent("Time between alerts",value:"\(model.options.ruleOptions.cooldown) min")}
                HStack {
                    Button("Snooze 15 min"){model.save{$0.ruleOptions.snoozeUntil=timestamp()+900}}
                    Button("Snooze 1 hour"){model.save{$0.ruleOptions.snoozeUntil=timestamp()+3600}}
                    if model.options.ruleOptions.snoozeUntil>timestamp() {
                        Button("Resume alerts"){model.save{$0.ruleOptions.snoozeUntil=0}}
                    }
                }
            }
        }.formStyle(.grouped)
    }
    private func timeOfDay(_ key:WritableKeyPath<Options,Int>) -> Binding<Date> {
        Binding(get:{
            let value=model.options[keyPath:key]
            return Calendar.current.date(bySettingHour:value/60,minute:value%60,second:0,of:Date()) ?? Date()
        },set:{date in
            let parts=Calendar.current.dateComponents([.hour,.minute],from:date)
            model.save{$0[keyPath:key]=(parts.hour ?? 0)*60+(parts.minute ?? 0)}
        })
    }

    private func reading(_ j:Int) -> String {
        if !model.options.connected(j) {return "Removed"}
        if model.options.paused(j) {return "Paused"}
        if j==1,profile==0,let status=model.claudeStatus,status.outcome != .ok {return status.detail}
        let v=model.values[j], seen=max(v.short?.seen ?? 0,v.week?.seen ?? 0)
        guard seen>0 else {return "Waiting for the first reading"}
        return (v.short?.valid==true || v.week?.valid==true ? "Updated " : "Out of date. Last reading ")+ago(seen)
    }

    private var health:some View {
        Form {
            Section("Monitoring"){
                LabeledContent("Placement",value:model.placement.rawValue)
                LabeledContent("Dock size limit",value:model.placement == .menuBar ? "Not used" : "\(Int(sizeLimit)) pt")
            }
            ForEach(0..<2,id:\.self){j in
                Section(names[j]) {
                    let v=model.values[j], seen=max(v.short?.seen ?? 0,v.week?.seen ?? 0)
                    LabeledContent("Status",value:reading(j))
                    LabeledContent("Last reading",value:seen==0 ? "None yet" : Date(timeIntervalSince1970:Double(seen)).formatted())
                    if model.options.connected(j),!model.options.paused(j),j==0 || profile==0 {
                        let due=j==0 ? model.next : model.claudeNext
                        LabeledContent("Next check",value:due<=timestamp() ? "Now" : Date(timeIntervalSince1970:Double(due)).formatted(date:.omitted,time:.shortened))
                    }
                }
            }
            Section {
                Button("Refresh readings"){model.refreshNow()}
                Button("Copy redacted summary"){
                    let statuses=(0..<2).map{names[$0]+": "+reading($0)}
                    let summary=(["AgentPulse "+Updater.version,"Placement: "+model.placement.rawValue]+statuses).joined(separator:"\n")
                    NSPasteboard.general.clearContents()
                    if NSPasteboard.general.setString(summary,forType:.string) {model.notice="Redacted summary copied."}
                }
                if !model.notice.isEmpty {Text(model.notice).foregroundStyle(.secondary)}
            }
        }.formStyle(.grouped)
    }

    private func draft<T>(_ path:WritableKeyPath<Options,T>) -> Binding<T> {
        Binding(get:{(model.scheduleDraft ?? model.options)[keyPath:path]},set:{value in
            var updated=model.scheduleDraft ?? model.options
            updated[keyPath:path]=value;model.scheduleDraft=updated
        })
    }
    private var schedule:some View {
        let current=model.scheduleDraft ?? model.options
        return Form {
            Picker("Action",selection:draft(\.scheduleAction)) {
                Text("Local reminder").tag("reminder");Text("First message").tag("message")
            }
            Toggle("Enable schedule",isOn:draft(\.startOn))
            Text(current.scheduleAction=="message" ? "First messages use provider allowance." : "Local reminders appear while AgentPulse is running.")
                .font(.caption).foregroundStyle(.secondary)
            DatePicker("Time",selection:Binding(get:{Calendar.current.date(bySettingHour:current.hour,minute:current.minute,second:0,of:Date()) ?? Date()},
                                                set:{d in let c=Calendar.current.dateComponents([.hour,.minute],from:d);draft(\.time).wrappedValue=String(format:"%02d:%02d",c.hour ?? 9,c.minute ?? 0)}),
                       displayedComponents:.hourAndMinute)
            LabeledContent("Days"){
                HStack(spacing:4){
                    ForEach(0..<7,id:\.self){d in
                        Button{var days=current.days;days[d].toggle();draft(\.days).wrappedValue=days} label:{
                            Text(["M","T","W","T","F","S","S"][d]).fontWeight(.semibold).frame(width:26,height:24)
                                .foregroundStyle(current.days[d] ? (scheme == .light ? Color.white : Color.black) : .secondary)
                                .background(current.days[d] ? accent : Color.primary.opacity(0.08),in:RoundedRectangle(cornerRadius:6))
                        }.buttonStyle(.plain).accessibilityAddTraits(current.days[d] ? [.isSelected] : []).accessibilityLabel(["Monday","Tuesday","Wednesday","Thursday","Friday","Saturday","Sunday"][d])
                    }
                }
            }
            if current.scheduleAction=="message" {
                TextField("Message",text:draft(\.message))
                if model.options.connectedCodex {TextField("Codex model",text:draft(\.codexModel))}
                if model.options.connectedClaude {TextField("Claude model",text:draft(\.claudeModel))}
            }
            ForEach(["codex","claude"],id:\.self){provider in
                if model.options.connected(provider=="claude" ? 1 : 0) {LabeledContent{
                    HStack {
                        Toggle("Enabled",isOn:draft(provider=="claude" ? \.claude : \.codex))
                        Button("Run saved action…"){model.runNow(provider)}
                    }
                } label: {
                    VStack(alignment:.leading){
                        Text((provider=="claude" ? "Claude" : "Codex")+(profile==0 ? "" : " · Profile \(profile)"))
                        Text("Next run: "+(Warmup.next(model.options,provider,after:Date())?.formatted() ?? "Off")).font(.caption).foregroundStyle(.secondary)
                        Text("Last run: "+Warmup.lastText(provider)).font(.caption).foregroundStyle(.secondary)
                    }
                }}
            }
            HStack {
                Button("Dry run"){
                    let times=["codex","claude"].compactMap{key in Warmup.next(current,key,after:Date()).map{key+" "+$0.formatted()}}
                    model.notice=times.isEmpty ? "Dry run · no scheduled run" : "Dry run · "+times.joined(separator:" · ")
                }
                Button("Save schedule"){if model.applySchedule(current) {model.scheduleDraft=nil}}.keyboardShortcut(.defaultAction).disabled(model.scheduleDraft==nil)
                if model.scheduleDraft != nil {
                    Button("Discard"){model.scheduleDraft=nil;model.notice=""}
                    Label("Unsaved changes",systemImage:"exclamationmark.circle").font(.caption)
                }
                Text(model.notice).font(.caption).foregroundStyle(.secondary)
            }
        }.formStyle(.grouped)
    }

    private var updates:some View {
        Form {
            LabeledContent("AgentPulse",value:Updater.version)
            Text(model.updateStatus ?? (model.options.lastCheck>0 ? "Last checked "+Date(timeIntervalSince1970:Double(model.options.lastCheck)).formatted() : "Not checked yet"))
                .foregroundStyle(.secondary)
            if let m=model.available {
                if let n=m.notes,!n.isEmpty {Text(n).font(.caption)}
                HStack {
                    Button("Install & restart"){model.installUpdate()}.keyboardShortcut(.defaultAction)
                    Button("Skip this version"){model.skipUpdate()}
                }
            } else {
                Button(model.checking ? "Checking…" : "Check for updates"){model.checkUpdates(manual:true)}.disabled(model.checking)
            }
            Toggle("Check automatically every day",isOn:Binding(get:{model.options.autoUpdate},set:{v in model.save{$0.autoUpdate=v}}))
            Text("Updates come from the public AgentPulse releases page. Each release is signed; AgentPulse checks the signature and the download's checksum before installing, and never restarts without asking.")
                .font(.caption).foregroundStyle(.secondary)
            Section("About") {
                Button("Release notes and downloads"){NSWorkspace.shared.open(URL(string:Updater.repo+"releases")!)}
                Button("Logo credits"){
                    if let url=Bundle.main.url(forResource:"provider-logos",withExtension:"html"){NSWorkspace.shared.open(url)}
                }
                Text("AgentPulse is an unofficial tool, not affiliated with OpenAI or Anthropic.").font(.caption).foregroundStyle(.secondary)
            }
        }.formStyle(.grouped)
    }
}

private struct QuotaRuleEditor: View {
    @State var rule:QuotaRule
    var onSave:(QuotaRule)->Void
    @Environment(\.dismiss) private var dismiss

    var body:some View {
        Form {
            TextField("Rule name",text:$rule.name)
            Picker("Trigger",selection:$rule.kind) {
                ForEach(QuotaRule.triggers.indices,id:\.self){i in
                    Text(QuotaRule.triggers[i].1).tag(QuotaRule.triggers[i].0)
                }
            }.onChange(of:rule.kind){kind in
                if kind=="pace" {rule.window="short"}
                rule.value=min(rule.maximum,rule.value)
            }
            Picker("Provider",selection:$rule.provider) {
                Text("All providers").tag("all");Text("Codex").tag("codex");Text("Claude").tag("claude")
            }
            if rule.kind != "pace" {
                Picker("Quota window",selection:$rule.window) {
                    Text("Five hours").tag("short");Text("Weekly").tag("weekly");Text("Both windows").tag("both")
                }
            }
            Picker("Delivery",selection:$rule.delivery) {
                Text("Bar and desktop").tag("both");Text("Bar only").tag("bar");Text("Desktop only").tag("desktop")
            }
            if ["low","pace","reminder"].contains(rule.kind) {
                Picker("Preset",selection:$rule.value) {
                    ForEach(Array(Set((rule.kind=="low" ? [5,10,15,25] : [5,15,30,60])+[rule.value])).sorted(),id:\.self){value in
                        Text(String(value)).tag(value)
                    }
                }
                TextField(rule.kind=="low" ? "Custom percent remaining" : "Custom minutes before reset",value:$rule.value,format:.number)
            }
            HStack {
                Button("Cancel"){dismiss()}
                Button("Save rule"){onSave(rule);dismiss()}.keyboardShortcut(.defaultAction).disabled(!rule.valid)
            }
        }.formStyle(.grouped).frame(width:460)
    }
}
