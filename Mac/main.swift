import AppKit
import CryptoKit
import SwiftUI
import UserNotifications

typealias Map = [String:Any]
let fm = FileManager.default
let env = ProcessInfo.processInfo.environment
let args = CommandLine.arguments
let base = fm.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support/AgentPulse")
// --warmup <provider> <profile> names its profile on the command line, because launchd starts it without the session environment.
let warmArg = args.firstIndex(of:"--warmup").flatMap { args.count>$0+2 ? args[$0+2] : nil }
let profile = min(99,max(0,Int(warmArg ?? env["AGENTPULSE_PROFILE"] ?? "0") ?? 0))
let root = base.appendingPathComponent(String(profile))
try fm.createDirectory(at: root, withIntermediateDirectories: true, attributes:[.posixPermissions:0o700])
let snapshot = root.appendingPathComponent("claude.json")
let directSnapshot = root.appendingPathComponent("claude-account-bound.json")
func timestamp() -> Int { Int(Date().timeIntervalSince1970) }
func span(_ s:Int) -> String { let s=max(0,s); return s>=3600 ? "\(s/3600)h \(s%3600/60)m" : "\(s/60)m" }

struct Meter: Codable {
    var remaining: Double
    var reset: Int
    var seen: Int
    var valid: Bool { reset > timestamp() && (0...900).contains(timestamp()-seen) }
    var label: String { valid ? (remaining > 0 && remaining < 1 ? "<1%" : "\(Int(remaining))%") : "—" }
    var time: String { Date(timeIntervalSince1970: Double(reset)).formatted(date:.abbreviated,time:.shortened) }
    var day: String { Date(timeIntervalSince1970: Double(reset)).formatted(.dateTime.weekday(.abbreviated).hour().minute()) }
}
struct Sample: Codable {
    var short: Meter?
    var week: Meter?
    var account: String?
    init(_ raw: Map = [:], claude: Bool = false) {
        for key in claude ? ["five_hour","seven_day"] : ["primary","secondary"] {
            guard let w = raw[key] as? Map,
                  let used = w[claude ? "used_percentage" : "usedPercent"] as? Double,
                  (0...100).contains(used),
                  let reset = w[claude ? "resets_at" : "resetsAt"] as? Int else { continue }
            let minutes = claude ? (key == "five_hour" ? 300 : 10080) : (w["windowDurationMins"] as? Int ?? 0)
            guard [300,10080].contains(minutes),reset > timestamp(), reset <= timestamp()+minutes*60+300 else {continue}
            let value = Meter(remaining:100-used,reset:reset,seen:timestamp())
            if minutes == 300 {short=value} else {week=value}
        }
    }
    var empty: Bool { short == nil && week == nil }
}
if args.contains("--capture") {
    let o=Options.load()
    guard o.connected(1),!o.paused(1) else {exit(0)}
    if let obj = try? JSONSerialization.jsonObject(with:FileHandle.standardInput.readDataToEndOfFile()) as? Map,
       let limits = obj["rate_limits"] as? Map {
        let sample = Sample(limits,claude:true)
        if sample.short != nil || sample.week != nil {
            try JSONEncoder().encode(sample).write(to:snapshot,options:.atomic)
            try fm.setAttributes([.posixPermissions:0o600],ofItemAtPath:snapshot.path)
            print("Claude · "+(sample.short?.label ?? "—"))
        }
    }
    exit(0)
}

let home = fm.homeDirectoryForCurrentUser.path
func tool(_ name:String) -> String? {
    var candidates = [home+"/.local/bin/"+name,"/opt/homebrew/bin/"+name,"/usr/local/bin/"+name]
    if name=="codex" {candidates.append("/Applications/Codex.app/Contents/Resources/codex")}
    if name=="claude" {candidates.append(home+"/.claude/local/claude")}
    return candidates.first(where:{fm.isExecutableFile(atPath:$0)})
}
// Child CLIs get the profile's config dirs and never an API key, matching session.sh. launchd's PATH is minimal, so node-based CLIs get the usual bins.
func toolEnvironment() -> [String:String] {
    var vars=env
    for k in ["OPENAI_API_KEY","CODEX_API_KEY","ANTHROPIC_API_KEY","ANTHROPIC_AUTH_TOKEN","CLAUDE_CODE_OAUTH_TOKEN","CLAUDECODE"] {vars.removeValue(forKey:k)}
    vars["PATH"]=[home+"/.local/bin","/opt/homebrew/bin","/usr/local/bin",vars["PATH"] ?? "/usr/bin:/bin:/usr/sbin:/sbin"].joined(separator:":")
    if profile>0 {vars["CODEX_HOME"]=root.appendingPathComponent("codex").path;vars["CLAUDE_CONFIG_DIR"]=root.appendingPathComponent("claude").path}
    return vars
}
func fetch() -> Sample {
    let process = Process(), input = Pipe(), output = Pipe()
    guard let path = tool("codex") else {return Sample()}
    process.executableURL=URL(fileURLWithPath:path)
    process.arguments=["app-server"]
    process.standardInput=input
    process.standardOutput=output
    process.standardError=FileHandle.nullDevice
    process.currentDirectoryURL=root
    process.environment=toolEnvironment()
    do { try process.run() } catch {return Sample()}
    defer {try? input.fileHandleForWriting.close(); if process.isRunning {process.terminate()}}
    DispatchQueue.global().asyncAfter(deadline:.now()+30) {if process.isRunning {process.terminate()}}
    func send(_ value:Map) throws {
        var bytes=try JSONSerialization.data(withJSONObject:value)
        bytes.append(10)
        try input.fileHandleForWriting.write(contentsOf:bytes)
    }
    var account:String?
    do {
        try send(["id":1,"method":"initialize","params":["clientInfo":["name":"agentpulse","title":"AgentPulse","version":Updater.version]]])
        var buffer=Data()
        while process.isRunning {
            let part=output.fileHandleForReading.availableData
            if part.isEmpty {break}
            buffer.append(part)
            if buffer.count>2_000_000 {break}
            while let end=buffer.firstIndex(of:10) {
                let line=buffer.prefix(upTo:end)
                buffer.removeSubrange(...end)
                guard let msg=try JSONSerialization.jsonObject(with:line) as? Map,let id=msg["id"] as? Int else {continue}
                if id==1 {
                    try send(["method":"initialized"])
                    try send(["id":2,"method":"account/read","params":["refreshToken":false]])
                } else if id==2 {
                    // Only a hash of the account identity is kept, to notice a sign-in change.
                    if let a=(msg["result"] as? Map)?["account"] as? Map,let email=a["email"] as? String {
                        let id=email.trimmingCharacters(in:.whitespaces).lowercased()+"\n"+String(describing:a["workspaceId"] ?? "")
                        account=SHA256.hash(data:Data(id.utf8)).map{String(format:"%02x",$0)}.joined()
                    }
                    try send(["id":3,"method":"account/rateLimits/read","params":NSNull()])
                } else if id==3 {
                    var s=Sample()
                    if let result=msg["result"] as? Map {
                        let buckets=result["rateLimitsByLimitId"] as? Map
                        let bucket=(buckets?["codex"] as? Map) ?? (result["rateLimits"] as? Map) ?? [:]
                        if (bucket["limitId"] as? String ?? "codex")=="codex" {s=Sample(bucket)}
                    }
                    s.account=account
                    return s
                }
            }
        }
    }catch {}
    var s=Sample()
    s.account=account
    return s
}
// Resolve the CLI identity without logging its response or retaining the email.
func claudeAccountFingerprint() -> String? {
    guard let path=tool("claude") else {return nil}
    let process=Process(), output=Pipe(), done=DispatchSemaphore(value:0)
    process.executableURL=URL(fileURLWithPath:path)
    process.arguments=["auth","status","--json"]
    process.environment=toolEnvironment()
    process.standardOutput=output
    process.standardError=FileHandle.nullDevice
    process.terminationHandler={_ in done.signal()}
    guard (try? process.run()) != nil else {return nil}
    guard done.wait(timeout:.now()+8) == .success else {process.terminate();return nil}
    guard process.terminationStatus==0,
          let user=try? JSONSerialization.jsonObject(with:output.fileHandleForReading.readDataToEndOfFile()) as? Map,
          user["loggedIn"] as? Bool == true,let email=user["email"] as? String,!email.isEmpty else {return nil}
    let organization=(user["orgId"] as? String) ?? (user["organizationId"] as? String) ?? ""
    let identity=email.trimmingCharacters(in:.whitespacesAndNewlines).lowercased()+"\n"+organization
    return SHA256.hash(data:Data(identity.utf8)).map{String(format:"%02x",$0)}.joined()
}
// v0.4 preferences kept per profile in options.json, shared with the --warmup runs launchd starts.
struct Options: Codable {
    var autoUpdate=true, skipVersion="", lastCheck=0
    var startOn=false, time="09:00", message="hi", codex=true, claude=true
    var days=[true,true,true,true,true,false,false] // Monday first
    var showCodex=true, showClaude=true, showBars=true, showPercent=true, showReset=true, showPace=true
    var fontFamily="", fontScale=100
    var alerts=true, lowThreshold=10, refreshMinutes=5
    var widget=WidgetPreferences()
    var ruleOptions=RuleOptions()
    var connectedCodex=true, connectedClaude=true, pauseCodex=false, pauseClaude=false
    var barHidden=false, scheduleAction="message"
    var scheduleRevision=""
    var codexModel="gpt-6-luna", claudeModel="haiku"
    var renewClaude=true
    func connected(_ j:Int) -> Bool {j==0 ? connectedCodex : connectedClaude}
    func paused(_ j:Int) -> Bool {j==0 ? pauseCodex : pauseClaude}
    var visibleAgents:[Int] { [connectedCodex && showCodex ? 0 : nil,connectedClaude && showClaude ? 1 : nil].compactMap{$0} }
    static let file=root.appendingPathComponent("options.json")
    init() {}
    init(from d:Decoder) throws {
        let c=try d.container(keyedBy:CodingKeys.self), o=Options()
        func v<T:Decodable>(_ k:CodingKeys,_ x:T) -> T { (try? c.decodeIfPresent(T.self,forKey:k)) ?? nil ?? x }
        autoUpdate=v(.autoUpdate,o.autoUpdate); skipVersion=v(.skipVersion,o.skipVersion); lastCheck=v(.lastCheck,o.lastCheck)
        startOn=v(.startOn,o.startOn); time=v(.time,o.time); message=v(.message,o.message)
        codex=v(.codex,o.codex); claude=v(.claude,o.claude); days=v(.days,o.days)
        showCodex=v(.showCodex,o.showCodex); showClaude=v(.showClaude,o.showClaude)
        showBars=v(.showBars,o.showBars); showPercent=v(.showPercent,o.showPercent)
        showReset=v(.showReset,o.showReset); showPace=v(.showPace,o.showPace)
        fontFamily=v(.fontFamily,o.fontFamily); fontScale=v(.fontScale,o.fontScale)
        alerts=v(.alerts,o.alerts); lowThreshold=v(.lowThreshold,o.lowThreshold); refreshMinutes=v(.refreshMinutes,o.refreshMinutes)
        widget=v(.widget,o.widget)
        ruleOptions=v(.ruleOptions,o.ruleOptions)
        connectedCodex=v(.connectedCodex,o.connectedCodex);connectedClaude=v(.connectedClaude,o.connectedClaude)
        pauseCodex=v(.pauseCodex,o.pauseCodex);pauseClaude=v(.pauseClaude,o.pauseClaude)
        barHidden=v(.barHidden,o.barHidden);scheduleAction=v(.scheduleAction,o.scheduleAction)
        scheduleRevision=v(.scheduleRevision,o.scheduleRevision)
        codexModel=v(.codexModel,o.codexModel);claudeModel=v(.claudeModel,o.claudeModel)
        renewClaude=v(.renewClaude,o.renewClaude)
        fix()
    }
    mutating func fix() {
        if time.range(of:"^([01][0-9]|2[0-3]):[0-5][0-9]$",options:.regularExpression)==nil {time="09:00"}
        if days.count != 7 {days=Options().days}
        if scheduleAction != "reminder" {scheduleAction="message"}
        if !scheduleRevision.isEmpty && UUID(uuidString:scheduleRevision)==nil {scheduleRevision="";startOn=false}
        let modelPattern="^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$"
        if codexModel.range(of:modelPattern,options:.regularExpression)==nil {codexModel="gpt-6-luna"}
        if claudeModel.range(of:modelPattern,options:.regularExpression)==nil {claudeModel="haiku"}
        fontScale=min(120,max(85,fontScale))
        if fontFamily.count>100 {fontFamily=""}
        lowThreshold=min(99,max(1,lowThreshold))
        widget.fix()
        ruleOptions.fix()
        if ![1,5,10,15].contains(refreshMinutes) {refreshMinutes=5}
        // A leading dash would be parsed as a CLI flag.
        message=String(message.trimmingCharacters(in:.whitespacesAndNewlines).drop(while:{$0=="-" || $0==" "}).prefix(200))
        if message.isEmpty {message="hi"}
    }
    static func load() -> Options { (try? JSONDecoder().decode(Options.self,from:Data(contentsOf:file))) ?? Options() }
    @discardableResult func save() -> Bool {
        var o=self;o.fix()
        do {
            let backup=Options.file.deletingLastPathComponent().appendingPathComponent("options.json.pre-0.6.1")
            if fm.fileExists(atPath:Options.file.path),!fm.fileExists(atPath:backup.path) {
                let original=try String(contentsOf:Options.file,encoding:.utf8)
                if !original.contains("\"layoutVersion\"") {try fm.copyItem(at:Options.file,to:backup)}
            }
            try JSONEncoder().encode(o).write(to:Options.file,options:.atomic)
            return true
        }
        catch {return false}
    }
    func font(_ size:CGFloat,weight:Font.Weight = .regular) -> Font {
        let scaled=size*CGFloat(fontScale)/100
        guard !fontFamily.isEmpty, let face=NSFontManager.shared.font(withFamily:fontFamily,traits:[],weight:5,size:scaled)
        else {return .system(size:scaled,weight:weight)}
        return .custom(face.fontName,fixedSize:scaled).weight(weight)
    }
    var hour:Int { Int(time.prefix(2)) ?? 9 }
    var minute:Int { Int(time.suffix(2)) ?? 0 }
}

// Scheduled start: one short message at a set time so the 5-hour window starts then.
enum Warmup {
    struct Result: Codable { var at:Int; var ok:Bool; var text:String; var reset:Int }
    static func file(_ provider:String) -> URL { root.appendingPathComponent("warmup-\(provider).json") }
    static func last(_ provider:String) -> Result? { try? JSONDecoder().decode(Result.self,from:Data(contentsOf:file(provider))) }
    static func lastText(_ provider:String) -> String {
        guard let r=last(provider) else {return "Never run"}
        return Date(timeIntervalSince1970:Double(r.at)).formatted(.dateTime.weekday(.abbreviated).hour().minute())+" · "+r.text
    }
    static func record(_ provider:String,_ ok:Bool,_ text:String,_ reset:Int=0) -> String {
        try? JSONEncoder().encode(Result(at:timestamp(),ok:ok,text:text,reset:reset)).write(to:file(provider),options:.atomic)
        return text
    }
    // Time-only checks, before any reading is taken. A late send would put the reset at the wrong time, so catch-up is limited to an hour.
    static func timeSkip(_ o:Options,_ provider:String,now:Date,ranToday:Bool) -> String? {
        let agent=provider=="claude" ? 1 : 0
        if !o.startOn || !o.connected(agent) || o.paused(agent) || !(provider=="claude" ? o.claude : o.codex) {return "Skipped · schedule is off"}
        let cal=Calendar.current
        guard let at=cal.date(bySettingHour:o.hour,minute:o.minute,second:0,of:now) else {return "Skipped · bad time"}
        let late=now.timeIntervalSince(at)
        if late < -120 || late > 3600 {return "Skipped · not within 60 min after \(o.time)"}
        if !o.days[(cal.component(.weekday,from:now)+5)%7] {return "Skipped · not a scheduled day"}
        if ranToday {return "Skipped · already ran today"}
        return nil
    }
    static func next(_ o:Options,_ provider:String,after now:Date) -> Date? {
        let j=provider=="claude" ? 1 : 0
        guard o.startOn,o.connected(j),!o.paused(j),j==1 ? o.claude : o.codex else {return nil}
        let cal=Calendar.current
        let day=cal.startOfDay(for:now)
        for offset in 0...7 {
            guard let date=cal.date(byAdding:.day,value:offset,to:day),
                  o.days[(cal.component(.weekday,from:date)+5)%7],
                  let due=cal.date(bySettingHour:o.hour,minute:o.minute,second:0,of:date),
                  cal.component(.hour,from:due)==o.hour,cal.component(.minute,from:due)==o.minute,
                  due>=now else {continue}
            return due
        }
        return nil
    }
    static func readingSkip(_ s:Sample) -> String? {
        if let w=s.week,w.valid,w.remaining<=0 {return "Skipped · weekly limit reached"}
        if let m=s.short,m.valid,m.remaining<100 {return "Skipped · a window is already running until "+Date(timeIntervalSince1970:Double(m.reset)).formatted(date:.omitted,time:.shortened)}
        return nil
    }
    static func read(_ provider:String) -> Sample {
        if provider=="codex" {return fetch()}
        if profile==0 {pollClaude()}
        return readClaude()
    }
    static func matches(_ options:Options,registration:String) -> Bool {
        options.scheduleRevision==registration
    }
    static func lock(_ provider:String) -> Int32? {
        let lock=open(root.appendingPathComponent("warmup-\(provider).lock").path,O_CREAT|O_RDWR|O_EXLOCK|O_NONBLOCK,0o600)
        return lock<0 ? nil : lock
    }
    // Sends one message through the provider's CLI in an empty folder without tools. Returns the problem, or nil when it was answered.
    static func send(_ provider:String,path:String,message:String,model:String,timeout:Int) -> String? {
        let name=provider=="claude" ? "Claude" : "Codex"
        let tmp=fm.temporaryDirectory.appendingPathComponent("agentpulse-start-"+UUID().uuidString)
        try? fm.createDirectory(at:tmp,withIntermediateDirectories:true)
        defer {try? fm.removeItem(at:tmp)}
        let p=Process(), out=Pipe()
        p.executableURL=URL(fileURLWithPath:path)
        p.arguments=provider=="claude"
            ? ["-p",message,"--model",model,"--max-turns","1","--tools","","--safe-mode","--strict-mcp-config","--no-session-persistence","--output-format","json"]
            : ["exec","-m",model,"-c","model_reasoning_effort=low","-s","read-only","--skip-git-repo-check","--ephemeral","-C",tmp.path,message]
        p.currentDirectoryURL=tmp
        p.environment=toolEnvironment()
        p.standardInput=FileHandle.nullDevice
        p.standardOutput=out
        p.standardError=FileHandle.nullDevice
        do {try p.run()} catch {return "could not start \(name)"}
        var killed=false
        DispatchQueue.global().asyncAfter(deadline:.now()+Double(timeout)) {if p.isRunning {killed=true;p.terminate()}}
        let output=out.fileHandleForReading.readDataToEndOfFile()
        p.waitUntilExit()
        if killed {return "\(name) did not answer in \(timeout<120 ? "\(timeout) s" : "\(timeout/60) min")"}
        var ok=p.terminationStatus==0
        if provider=="claude",ok {ok=((try? JSONSerialization.jsonObject(with:output)) as? Map)?["is_error"] as? Bool==false}
        return ok ? nil : "\(name) returned an error (exit \(p.terminationStatus))"
    }
    static func run(_ provider:String,manual:Bool,registration:String="") -> String {
        let name=provider=="claude" ? "Claude" : "Codex"
        // One run per provider and profile at a time.
        guard let lock=lock(provider) else {return "Skipped · another run is in progress"}
        defer {close(lock)}
        let o=Options.load()
        let agent=provider=="claude" ? 1 : 0
        if o.scheduleAction != "message" || !o.connected(agent) || o.paused(agent) ||
            (!manual && !matches(o,registration:registration)) {return "Skipped · scheduled provider or action changed"}
        if !manual {
            let ran=last(provider).map{$0.ok && Calendar.current.isDateInToday(Date(timeIntervalSince1970:Double($0.at)))} ?? false
            if let skip=timeSkip(o,provider,now:Date(),ranToday:ran) {return ran ? skip : record(provider,false,skip)}
        }
        let before=read(provider)
        if let skip=readingSkip(before) {return record(provider,false,skip,before.short?.reset ?? 0)}
        guard let path=tool(provider) else {return record(provider,false,"Failed · \(name) CLI not found")}
        if !manual {
            let latest=Options.load()
            guard matches(latest,registration:registration),
                  timeSkip(latest,provider,now:Date(),ranToday:false)==nil,
                  latest.scheduleAction=="message" else {return "Skipped · scheduled provider or action changed"}
        }
        if let problem=send(provider,path:path,message:o.message,model:provider=="claude" ? o.claudeModel : o.codexModel,timeout:180) {
            return record(provider,false,"Failed · "+problem)
        }
        Thread.sleep(forTimeInterval:15)
        let after=read(provider)
        if let m=after.short,m.valid {return record(provider,true,"Sent · window resets "+Date(timeIntervalSince1970:Double(m.reset)).formatted(date:.omitted,time:.shortened),m.reset)}
        return record(provider,true,"Sent · new reset time not confirmed yet")
    }
    // One LaunchAgent per provider and profile; launchd runs a missed calendar job after wake, and the 60-min check above limits catch-up.
    static func label(_ provider:String) -> String { "local.agentpulse.warmup.\(provider).\(profile)" }
    static func plistURL(_ provider:String) -> URL { fm.homeDirectoryForCurrentUser.appendingPathComponent("Library/LaunchAgents/\(label(provider)).plist") }
    static func plist(_ provider:String,_ o:Options,binary:String) throws -> Data {
        let times:[[String:Int]]=(0..<7).filter{o.days[$0]}.map{["Weekday":$0+1,"Hour":o.hour,"Minute":o.minute]}
        let arguments=[binary,"--warmup",provider,String(profile)]+(o.scheduleRevision.isEmpty ? [] : [o.scheduleRevision])
        let dict:[String:Any]=["Label":label(provider),"ProgramArguments":arguments,
                               "StartCalendarInterval":times,"ProcessType":"Background","RunAtLoad":false,
                               "StandardOutPath":"/dev/null","StandardErrorPath":"/dev/null"]
        return try PropertyListSerialization.data(fromPropertyList:dict,format:.xml,options:0)
    }
    @discardableResult static func launchctl(_ a:[String]) -> Int32 {
        let p=Process()
        p.executableURL=URL(fileURLWithPath:"/bin/launchctl")
        p.arguments=a
        p.standardOutput=FileHandle.nullDevice
        p.standardError=FileHandle.nullDevice
        guard (try? p.run()) != nil else {return -1}
        p.waitUntilExit()
        return p.terminationStatus
    }
    // Rewrites both LaunchAgents from the saved options; returns an error message or nil.
    static func apply(_ o:Options,providers:[String]=["codex","claude"]) -> String? {
        let domain="gui/\(getuid())"
        var failure:String?
        for provider in providers {
            let job="\(domain)/\(label(provider))"
            if launchctl(["bootout",job]) != 0 && launchctl(["print",job]) == 0 {
                failure="Could not unload the \(provider) schedule";continue
            }
            let url=plistURL(provider)
            let agent=provider=="claude" ? 1 : 0
            guard o.scheduleAction=="message",o.startOn,o.connected(agent),!o.paused(agent),
                  provider=="claude" ? o.claude : o.codex,o.days.contains(true),let bin=Bundle.main.executablePath else {
                if fm.fileExists(atPath:url.path) {do {try fm.removeItem(at:url)} catch {failure="Could not remove the \(provider) schedule"}}
                continue
            }
            do {
                try fm.createDirectory(at:url.deletingLastPathComponent(),withIntermediateDirectories:true)
                try plist(provider,o,binary:bin).write(to:url,options:.atomic)
                if launchctl(["bootstrap",domain,url.path]) != 0 {failure="launchctl could not load the \(provider) schedule"}
            } catch {failure="Could not write the \(provider) schedule"}
        }
        return failure
    }
}

// Updates come from the public releases-only repo. manifest.json is signed (ECDSA P-256, SHA-256,
// raw r||s) with a key kept off GitHub; the download must then match the manifest's size and SHA-256.
enum Updater {
    static let version="0.7.0"
    static let repo="https://github.com/mehedee/agent-pulse-releases/"
    // The repo's address before it moved. Versions up to 0.7.0 only accept downloads from here, so manifests still use it.
    static let oldRepo="https://github.com/mehedee-hasan/agent-pulse-releases/"
    static let key=try! P256.Signing.PublicKey(rawRepresentation:Data(base64Encoded:"5F1pxirsDCVODIcDs0cqZFmGzkzlvE9kyXp9imWgPxggUuWHcDjQlI3xu52BnlJKfl5yNc7I/hiQII4q1UsXRQ==")!)
    struct Asset: Codable { var url:String; var sha256:String; var size:Int }
    struct Manifest: Codable { var version:String; var notes:String?; var published:String?; var win:Asset?; var mac:Asset? }
    struct Failure: LocalizedError { var errorDescription:String? ; init(_ s:String){errorDescription=s} }
    static func verify(_ data:Data,_ sig:Data,_ key:P256.Signing.PublicKey) -> Bool {
        guard sig.count==64,let s=try? P256.Signing.ECDSASignature(rawRepresentation:sig) else {return false}
        return key.isValidSignature(s,for:data)
    }
    static func newer(_ a:String,_ b:String) -> Bool {
        func parts(_ s:String) -> [Int]? {
            let p=s.split(separator:".",omittingEmptySubsequences:false).map{Int($0)}
            return p.isEmpty || p.count>4 || p.contains(nil) ? nil : p.map{$0!}+Array(repeating:0,count:4-p.count)
        }
        guard let x=parts(a),let y=parts(b) else {return false}
        return x.lexicographicallyPrecedes(y)==false && x != y
    }
    static func allowed(_ url:String) -> Bool {
        [repo,oldRepo].contains{url.hasPrefix($0+"releases/download/")} && url.hasSuffix(".dmg") && !url.contains("..") && !url.contains("?") && !url.contains("#") && URL(string:url) != nil
    }
    // Returns the manifest when it is correctly signed and newer; nil when up to date.
    static func accept(_ data:Data,_ sig:Data,key:P256.Signing.PublicKey=key,current:String=version) throws -> Manifest? {
        if data.count>65536 {throw Failure("Update manifest is too large.")}
        if !verify(data,sig,key) {throw Failure("Update signature is not valid.")}
        guard let m=try? JSONDecoder().decode(Manifest.self,from:data),let mac=m.mac,!m.version.isEmpty else {throw Failure("Update manifest is incomplete.")}
        if !allowed(mac.url) {throw Failure("Unexpected download location.")}
        return newer(m.version,current) ? m : nil
    }
    static func get(_ url:URL,limit:Int) throws -> Data {
        var req=URLRequest(url:url,timeoutInterval:30)
        req.setValue("AgentPulse/"+version,forHTTPHeaderField:"User-Agent")
        let done=DispatchSemaphore(value:0)
        var result:Data?
        URLSession.shared.dataTask(with:req){d,r,_ in if (r as? HTTPURLResponse)?.statusCode==200 {result=d}; done.signal()}.resume()
        done.wait()
        guard let result,result.count<=limit else {throw Failure("Could not reach the releases page.")}
        return result
    }
    static func check() throws -> Manifest? {
        let feed=repo+"releases/latest/download/"
        let data=try get(URL(string:feed+"manifest.json")!,limit:65536)
        let text=String(decoding:try get(URL(string:feed+"manifest.json.sig")!,limit:4096),as:UTF8.self)
        guard let sig=Data(base64Encoded:text.trimmingCharacters(in:.whitespacesAndNewlines)) else {throw Failure("Update signature is not valid.")}
        return try accept(data,sig)
    }
    @discardableResult static func run(_ path:String,_ a:[String]) -> (Int32,Data) {
        let p=Process(), out=Pipe()
        p.executableURL=URL(fileURLWithPath:path)
        p.arguments=a
        p.standardOutput=out
        p.standardError=FileHandle.nullDevice
        guard (try? p.run()) != nil else {return (-1,Data())}
        let data=out.fileHandleForReading.readDataToEndOfFile()
        p.waitUntilExit()
        return (p.terminationStatus,data)
    }
    static func download(_ a:Asset) throws -> URL {
        guard allowed(a.url),let url=URL(string:a.url) else {throw Failure("Unexpected download location.")}
        var req=URLRequest(url:url,timeoutInterval:120)
        req.setValue("AgentPulse/"+version,forHTTPHeaderField:"User-Agent")
        let done=DispatchSemaphore(value:0)
        var file:URL?
        let dir=fm.temporaryDirectory.appendingPathComponent("AgentPulse-update-"+UUID().uuidString)
        try fm.createDirectory(at:dir,withIntermediateDirectories:true)
        URLSession.shared.downloadTask(with:req){tmp,r,_ in
            if let tmp,(r as? HTTPURLResponse)?.statusCode==200 {
                let dst=dir.appendingPathComponent("AgentPulse.dmg")
                if (try? fm.moveItem(at:tmp,to:dst)) != nil {file=dst}
            }
            done.signal()
        }.resume()
        done.wait()
        guard let file,let data=try? Data(contentsOf:file,options:.mappedIfSafe) else {throw Failure("Download failed.")}
        let hash=SHA256.hash(data:data).map{String(format:"%02x",$0)}.joined()
        if data.count != a.size || hash != a.sha256.lowercased() {try? fm.removeItem(at:dir);throw Failure("Download does not match the signed manifest.")}
        return file
    }
    // Mounts the verified DMG, checks the app's code signature, swaps it in for the running bundle and relaunches.
    static func install(_ dmg:URL) throws {
        let (status,out)=run("/usr/bin/hdiutil",["attach","-nobrowse","-readonly","-noautoopen","-plist",dmg.path])
        guard status==0,let info=try? PropertyListSerialization.propertyList(from:out,format:nil) as? Map,
              let mount=(info["system-entities"] as? [Map])?.compactMap({$0["mount-point"] as? String}).first else {throw Failure("Could not open the update.")}
        defer {run("/usr/bin/hdiutil",["detach","-quiet","-force",mount])}
        let staged=dmg.deletingLastPathComponent().appendingPathComponent("AgentPulse.app")
        try? fm.removeItem(at:staged)
        if run("/usr/bin/ditto",[mount+"/AgentPulse.app",staged.path]).0 != 0 {throw Failure("Could not copy the update.")}
        if run("/usr/bin/codesign",["--verify","--deep","--strict",staged.path]).0 != 0 {throw Failure("The update's code signature is not valid.")}
        guard Bundle(url:staged)?.bundleIdentifier==Bundle.main.bundleIdentifier else {throw Failure("The update is not AgentPulse.")}
        let target=Bundle.main.bundleURL
        let backup=base.appendingPathComponent("AgentPulse-previous.app")
        try? fm.removeItem(at:backup)
        try fm.moveItem(at:target,to:backup)
        if run("/usr/bin/ditto",[staged.path,target.path]).0 != 0 {
            try? fm.removeItem(at:target)
            try? fm.moveItem(at:backup,to:target)
            throw Failure("Could not replace the app; the previous version was restored.")
        }
        try? fm.removeItem(at:staged)
        // Waits for this process to exit, then opens the new bundle.
        let p=Process()
        p.executableURL=URL(fileURLWithPath:"/bin/sh")
        p.arguments=["-c","while kill -0 \"$1\" 2>/dev/null; do sleep 0.2; done; /usr/bin/open \"$0\"",target.path,String(getpid())]
        try p.run()
    }
}

let names=["ChatGPT · Codex","Claude"], shortNames=["Codex","Claude"]
enum Placement:String,CaseIterable { case floating="Floating", dockLeft="Beside Dock · left", dockRight="Beside Dock · right", menuBar="Menu bar" }
let compactSize=CGSize(width:210,height:52), tallSize=CGSize(width:340,height:380)
let placementKey="placement-\(profile)"
// Resident frame for the Dock placements, in screen coordinates (origin bottom left). Pure so --selftest can check it.
// The panel never rises above the Dock: it sits in the Dock's row in the chosen bottom corner, clear of the Dock's own frame.
func dockPlacement(screen f:NSRect,visible v:NSRect,dock d:NSRect?,left:Bool,wanted:CGSize) -> NSRect {
    let band=v.minY-f.minY, h=min(wanted.height,dockHeightLimit(screen:f,visible:v))
    let w=min(wanted.width,dockCorner(screen:f,visible:v,dock:d,left:left))
    if band>4 {return NSRect(x:left ? f.minX+8 : f.maxX-8-w,y:(f.minY+(band-h)/2).rounded(),width:w,height:h)}
    // Dock hidden (auto-hide) or on a side of the screen: bottom corner of the free area at strip height.
    let side=v.minX>f.minX+1 || v.maxX<f.maxX-1
    return NSRect(x:left ? v.minX+8 : v.maxX-8-w,y:f.minY+(side ? 8 : 4),width:w,height:h)
}
// The tallest bar that fits: the Dock's row less a few points, or strip height when the Dock is hidden or on a side.
func dockHeightLimit(screen f:NSRect,visible v:NSRect) -> CGFloat {
    let band=v.minY-f.minY
    return band>4 ? min(band,max(36,band-6)) : compactSize.height
}
// The free width beside the Dock: screen edge to the Dock's edge, less 8pt margins on both sides.
func dockCorner(screen f:NSRect,visible v:NSRect,dock d:NSRect?,left:Bool) -> CGFloat {
    guard v.minY-f.minY>4 else {return v.width/2-16}
    return max(120,d.map{left ? $0.minX-f.minX-16 : f.maxX-$0.maxX-16} ?? f.width*0.22)
}
// The first level of detail that fits; the last one is the smallest.
func fittingDetail(_ widths:[CGFloat],in room:CGFloat) -> Int { widths.firstIndex{$0<=room} ?? max(0,widths.count-1) }
// The Dock bar's frame in screen coordinates. CGWindowList does not expose the bar (only a full-screen Dock window),
// so Accessibility is used when this app is already trusted (never prompts); otherwise an estimate from the Dock's preferences.
func dockBounds(_ screen:NSScreen) -> NSRect? {
    let f=screen.frame, band=screen.visibleFrame.minY-f.minY
    guard band>4 else {return nil}
    if AXIsProcessTrusted(),let pid=NSRunningApplication.runningApplications(withBundleIdentifier:"com.apple.dock").first?.processIdentifier {
        var kids:CFTypeRef?
        if AXUIElementCopyAttributeValue(AXUIElementCreateApplication(pid),kAXChildrenAttribute as CFString,&kids) == .success,let list=kids as? [AXUIElement] {
            for el in list {
                var role:CFTypeRef?, pos:CFTypeRef?, size:CFTypeRef?
                guard AXUIElementCopyAttributeValue(el,kAXRoleAttribute as CFString,&role) == .success,role as? String=="AXList",
                      AXUIElementCopyAttributeValue(el,kAXPositionAttribute as CFString,&pos) == .success,
                      AXUIElementCopyAttributeValue(el,kAXSizeAttribute as CFString,&size) == .success else {continue}
                var p=CGPoint.zero, s=CGSize.zero
                AXValueGetValue(pos as! AXValue,.cgPoint,&p); AXValueGetValue(size as! AXValue,.cgSize,&s)
                // AX uses top-left coordinates from the primary screen.
                let top=NSScreen.screens.first?.frame.maxY ?? f.maxY
                let r=NSRect(x:p.x,y:top-p.y-s.height,width:s.width,height:s.height)
                if s.width>0,r.intersects(f) {return r}
            }
        }
    }
    // Estimate: Finder, kept apps, other running apps, recents, kept folders and Trash, with separators between groups.
    let dock=UserDefaults(suiteName:"com.apple.dock")
    let tile=CGFloat(dock?.double(forKey:"tilesize") ?? 48).clamped(16,128)
    let kept=(dock?.array(forKey:"persistent-apps") as? [[String:Any]] ?? []).compactMap{($0["tile-data"] as? [String:Any])?["bundle-identifier"] as? String}
    let running=NSWorkspace.shared.runningApplications.filter{$0.activationPolicy == .regular && !kept.contains($0.bundleIdentifier ?? "") && $0.bundleIdentifier != "com.apple.finder"}.count
    let recents=dock?.object(forKey:"show-recents") as? Bool ?? true ? 3 : 0
    let others=(dock?.array(forKey:"persistent-others") ?? []).count
    let tiles=CGFloat(1+kept.count+running+recents+others+1), separators=CGFloat(running+recents>0 ? 2 : 1)
    let w=min(f.width,tiles*tile*1.2+separators*tile*0.6+tile*0.5)
    return NSRect(x:f.midX-w/2,y:f.minY,width:w,height:band)
}
extension Comparable { func clamped(_ lo:Self,_ hi:Self) -> Self { min(hi,max(lo,self)) } }
// A new or stale window cannot support a pace forecast.
enum QuotaPace: Equatable {
    case learning, onPace, atRisk
    static func classify(_ meter:Meter?,now:Int=timestamp()) -> Self? {
        guard let meter, meter.reset>now, (0...900).contains(now-meter.seen) else {return nil}
        if meter.remaining<=0 {return .atRisk}
        let remaining=meter.reset-now, elapsed=18000-remaining
        guard elapsed>=300 else {return .learning}
        return meter.remaining*Double(elapsed)<(100-meter.remaining)*Double(remaining) ? .atRisk : .onPace
    }
    var symbol:String {
        switch self {case .learning:return "clock";case .onPace:return "checkmark";case .atRisk:return "exclamationmark"}
    }
    var label:String {
        switch self {case .learning:return "Learning pace";case .onPace:return "On pace";case .atRisk:return "At risk"}
    }
}
func pace(_ m:Meter?) -> (String,Bool) {
    guard let m,m.valid else {return ("Waiting for fresh usage",false)}
    let left=m.remaining, used=100-left, rest=m.reset-timestamp(), elapsed=Double(18000-rest)/60, remain=Double(rest)/60
    if left<=0 {return ("Limit reached · back in "+span(rest),true)}
    if elapsed<5 || used<=0 {return ("Full allowance · resets in "+span(rest),false)}
    let burn=used/elapsed, empty=left/burn
    if empty<remain {return ("At this pace you run out in "+span(Int(empty*60))+", before the reset",true)}
    return ("On pace · about \(max(0,Int((left-burn*remain).rounded())))% left at reset",false)
}
final class Model:ObservableObject {
    @Published var values=[Sample(),Sample()]
    @Published var placement=Placement(rawValue:UserDefaults.standard.string(forKey:placementKey) ?? "") ?? .dockRight
    @Published var size=compactSize
    // Dock mode: the frame place() actually gave the resident strip, and the detail flyout above it with its own saved size.
    @Published var shown=compactSize
    @Published var flyout=false
    @Published var flyoutSize=tallSize
    @Published var options=Options.load()
    @Published var available:Updater.Manifest?
    @Published var updateStatus:String?
    @Published var checking=false
    @Published var notice=""
    @Published var claudeStatus=ClaudeStatus.load()
    @Published var renewing=false
    @Published var detail=0
    // Kept here so closing Settings does not lose unsaved schedule edits.
    @Published var scheduleDraft:Options?
    var claudeFailures=0
    @Published var floatingOrigin: NSPoint?
    var previous=[Meter?](repeating:nil,count:2)
    var ruleBaseline=[Sample(),Sample()]
    var barReset=[(String,Int)?](repeating:nil,count:2)
    var lastNotification=[String?](repeating:nil,count:2)
    var lastReminderMinute = -1
    let ledger=LocalAlertLedger(file:root.appendingPathComponent("alert-rules.json"))
    var busy=false, next=0, claudeBusy=false, claudeNext=0, failures=0
    init() {
        if let a=UserDefaults.standard.array(forKey:"floating-\(profile)") as? [Double],a.count==2,a.allSatisfy(\.isFinite) {
            floatingOrigin=NSPoint(x:a[0],y:a[1])
        }
        size=savedSize()
        if let a=UserDefaults.standard.array(forKey:"flyout-\(profile)") as? [Double],a.count==2 {flyoutSize=clampFlyout(CGSize(width:a[0],height:a[1]))}
    }
    func sizeKey(_ p:Placement) -> String { "size-\(profile)-\(p == .menuBar ? "menu" : p == .floating ? "floating" : p == .dockLeft ? "left" : "right")" }
    func savedSize() -> CGSize {
        if let a=UserDefaults.standard.array(forKey:sizeKey(placement)) as? [Double],a.count==2 {return clamp(CGSize(width:a[0],height:a[1]))}
        if placement == .floating {return clamp(CGSize(width:420,height:CGFloat(options.widget.maxHeight)))}
        return compactSize
    }
    // In the Dock placements the resident panel is always a strip; an older Tall/Wide size keeps only its width.
    func clamp(_ s:CGSize) -> CGSize {
        if placement == .floating {return CGSize(width:min(720,max(220,s.width)),height:CGFloat(options.widget.maxHeight))}
        return CGSize(width:min(560,max(120,s.width)),height:compactSize.height)
    }
    func clampFlyout(_ s:CGSize) -> CGSize { CGSize(width:min(560,max(260,s.width)),height:min(420,max(140,s.height))) }
    func resize(_ s:CGSize,save:Bool=false) {
        size=clamp(s)
        if save {UserDefaults.standard.set([Double(size.width),Double(size.height)],forKey:sizeKey(placement))}
        place()
    }
    func resizeFlyout(_ s:CGSize,save:Bool=false) {
        flyoutSize=clampFlyout(s)
        if save {UserDefaults.standard.set([Double(flyoutSize.width),Double(flyoutSize.height)],forKey:"flyout-\(profile)")}
        placeFlyout()
    }
    func saveFloatingPosition() {
        let key="floating-\(profile)"
        if let point=floatingOrigin {UserDefaults.standard.set([Double(point.x),Double(point.y)],forKey:key)}
        else {UserDefaults.standard.removeObject(forKey:key)}
    }
    func showFlyout(_ on:Bool) { flyout=on; placeFlyout() }
    func update(_ j:Int,_ sample:Sample) {
        guard options.connected(j),!options.paused(j) else {return}
        let oldReading=ruleBaseline[j],sameAccount=oldReading.account==sample.account
        if !sameAccount {previous[j]=nil;barReset[j]=nil;lastNotification[j]=nil}
        var baseline=sameAccount ? oldReading : Sample()
        notifyRules(j,sample,baseline,reminders:false)
        baseline.account=sample.account
        if let reading=sample.short,reading.valid,reading.seen >= (baseline.short?.seen ?? 0) {baseline.short=reading}
        if let reading=sample.week,reading.valid,reading.seen >= (baseline.week?.seen ?? 0) {baseline.week=reading}
        ruleBaseline[j]=baseline
        values[j]=sample
        guard let m=sample.short,m.valid else {return}
        defer {previous[j]=m}
        guard let old=previous[j] else {return}
        let reset=sample.account != nil && sameAccount && old.reset<=timestamp() && m.reset>old.reset && m.remaining>old.remaining
        let threshold=Double(options.lowThreshold)
        let low=old.reset==m.reset && ((old.remaining>threshold && m.remaining<=threshold)||(old.remaining>0 && m.remaining==0))
        if options.ruleOptions.rules == nil && options.alerts && !options.ruleOptions.muted(Date()) && (reset || low) {
            let msg=UNMutableNotificationContent()
            msg.title=names[j]
            msg.body=(reset ? "Allowance restored · " : "")+m.label+" left"
            UNUserNotificationCenter.current().add(UNNotificationRequest(identifier:"quota-\(profile)-\(j)-\(m.reset)-\(m.label)",content:msg,trigger:nil),withCompletionHandler:nil)
        }
    }
    func deliver(_ j:Int,_ text:String,identifier:String) {
        let message=UNMutableNotificationContent()
        message.title=names[j];message.body=text
        UNUserNotificationCenter.current().add(UNNotificationRequest(identifier:identifier,content:message,trigger:nil),withCompletionHandler:nil)
    }
    func notifyRules(_ j:Int,_ sample:Sample,_ baseline:Sample,reminders:Bool) {
        guard options.connected(j),!options.paused(j),let rules=options.ruleOptions.rules else {return}
        let now=timestamp(), silent=options.ruleOptions.muted(Date())
        let source="provider-\(j)-"+(sample.account ?? "current-profile")
        var messages=[String]()
        for rule in rules where (rule.kind=="reminder")==reminders {
            for weekly in [false,true] where rule.applies(j,weekly:weekly) {
                // A historical reset requires an account-bound reading.
                if rule.kind=="reset" && sample.account==nil {continue}
                guard let reading=weekly ? sample.week : sample.short,
                      rule.triggered(weekly ? baseline.week : baseline.short,reading,at:now) else {continue}
                if rule.kind=="reset",rule.delivery != "desktop" {barReset[j]=(rule.message(reading,weekly:weekly),now+300)}
                guard options.alerts,rule.delivery != "bar" else {continue}
                let key=source+"/\(weekly)/\(reading.reset)/\(rule.id)"
                if ledger.claim(key,until:reading.reset,source:source,now:now,cooldown:options.ruleOptions.cooldown,silent:silent) {
                    let text=rule.message(reading,weekly:weekly)
                    if !messages.contains(text) {messages.append(text)}
                }
            }
        }
        if !messages.isEmpty {
            lastNotification[j]=messages.joined(separator:" · ")
            let extra=messages.count>2 ? " · \(messages.count-2) more in Usage details" : ""
            deliver(j,messages.prefix(2).joined(separator:" · ")+extra,identifier:"quota-\(j)-\(now)")
        }
    }
    func reminders() {
        let now=Date(), tick=timestamp()
        guard tick/60 != lastReminderMinute else {return}
        lastReminderMinute=tick/60
        for j in 0..<2 {
            notifyRules(j,values[j],Sample(),reminders:true)
            guard options.scheduleAction=="reminder" else {continue}
            let provider=j==0 ? "codex" : "claude"
            guard let due=Warmup.next(options,provider,after:now.addingTimeInterval(-65)),due<=now else {continue}
            let key="schedule-\(provider)-\(Int(due.timeIntervalSince1970))"
            if ledger.claim(key,until:tick+86400,source:key+"/unused",now:tick,cooldown:0,silent:false) {
                deliver(j,"Scheduled reminder · profile \(profile)",identifier:key)
                _=Warmup.record(provider,true,"Local reminder delivered")
            }
        }
    }
    func refresh(){
        reminders()
        let claude=options.connected(1) && !options.paused(1) ? readClaude() : Sample()
        if claude.empty {values[1]=Sample()} else {update(1,claude)}
        if options.connected(1),!options.paused(1),profile==0,!claudeBusy,timestamp()>=claudeNext {
            claudeBusy=true
            claudeNext=timestamp()+180
            DispatchQueue.global(qos:.utility).async {
                let status=pollClaude()
                DispatchQueue.main.async {self.finishClaude(status);self.refresh();place()}
            }
        }
        if options.autoUpdate,!checking,timestamp()-options.lastCheck>=86400 {checkUpdates(manual:false)}
        guard options.connected(0),!options.paused(0),!busy,timestamp()>=next else {objectWillChange.send();return}
        busy=true
        DispatchQueue.global(qos:.utility).async {
            let v=fetch()
            DispatchQueue.main.async {
                self.busy=false
                guard self.options.connected(0),!self.options.paused(0) else {return}
                if v.empty {
                    // A failed or timed-out read keeps the last good reading; Meter.valid still expires it after 15 minutes.
                    self.next=timestamp()+min(900,30<<min(5,self.failures))
                    self.failures+=1
                    if let a=v.account,let old=self.values[0].account,a != old {self.values[0]=Sample();self.previous[0]=nil}
                    else {self.objectWillChange.send()}
                    return
                }
                self.failures=0
                if v.account != self.values[0].account,self.values[0].account != nil {self.previous[0]=nil}
                self.update(0,v)
                place()
                let interval=self.options.refreshMinutes*60
                self.next=min(timestamp()+interval,max(timestamp()+15,(v.short?.reset ?? timestamp()+interval)+2))
            }
        }
    }
    func refreshNow() {next=0;if !claudeBusy {claudeNext=0};refresh();place()}
    func finishClaude(_ status:ClaudeStatus) {
        claudeBusy=false;renewing=false
        guard options.connected(1),!options.paused(1) else {return}
        claudeStatus=status
        claudeFailures=status.outcome == .ok ? 0 : claudeFailures+1
        claudeNext=timestamp()+status.wait(failures:claudeFailures)
    }
    // Sends one small message on request, so the person decides when it may start a new 5-hour window.
    func renewClaude() {
        guard !claudeBusy,options.connected(1),!options.paused(1) else {return}
        let alert=NSAlert()
        alert.messageText="Renew the Claude sign-in?"
        alert.informativeText="AgentPulse sends one small message through Claude Code so it renews its own sign-in. This uses a little allowance and starts a 5-hour window if none is running."
        alert.addButton(withTitle:"Renew");alert.addButton(withTitle:"Cancel")
        NSApp.activate(ignoringOtherApps:true)
        guard alert.runModal() == .alertFirstButtonReturn else {return}
        claudeBusy=true;renewing=true
        DispatchQueue.global(qos:.userInitiated).async {
            let status=pollClaude(manual:true)
            DispatchQueue.main.async {
                self.finishClaude(status)
                self.notice=status.outcome == .ok ? "Claude sign-in renewed." : "Not renewed. "+status.detail+". Open Claude Code and sign in."
                self.refresh();place()
            }
        }
    }
    // A provider that cannot be read and has no usable last value.
    func problem(_ j:Int) -> Bool {
        guard j==1,slot(1).remaining==nil,let status=claudeStatus else {return false}
        return status.outcome != .ok
    }
    func lowFill(_ j:Int) -> Bool {
        options.widget.fill != "off" && values[j].short?.valid==true && slot(j).level == .critical
    }
    func warning(_ j:Int) -> String? {
        if let rules=options.ruleOptions.rules {
            if let recent=barReset[j],recent.1>timestamp(),values[j].account != nil,
               values[j].short?.valid==true || values[j].week?.valid==true {return recent.0}
            for weekly in [false,true] {
                guard let meter=weekly ? values[j].week : values[j].short else {continue}
                if let rule=rules.first(where:{$0.delivery != "desktop" && $0.applies(j,weekly:weekly) &&
                    ($0.active(meter,at:timestamp()) || ($0.kind=="reminder" && $0.triggered(nil,meter,at:timestamp())))}) {
                    return rule.message(meter,weekly:weekly)
                }
            }
            return nil
        }
        guard let short=values[j].short,short.valid else {return nil}
        if short.remaining <= Double(options.lowThreshold) {return short.remaining==0 ? "Five-hour allowance exhausted" : "Five-hour allowance low"}
        if options.showPace,QuotaPace.classify(short) == .atRisk {return "High pace · projected exhaustion before reset"}
        return nil
    }
    // Spoken by VoiceOver for the bar and the menu bar item.
    func summary(_ j:Int) -> String {
        func part(_ weekly:Bool) -> String {
            let s=slot(j,weekly:weekly), name=weekly ? "weekly" : "5-hour"
            guard s.remaining != nil else {return name+" "+(s.note ?? "unavailable").lowercased()}
            return "\(name) \(s.value) \(options.widget.mode), resets in \(s.countdown)"+(s.stale ? ", last known value" : "")
        }
        return ([shortNames[j],part(false),part(true)]+[warning(j)].compactMap{$0}).joined(separator:" · ")
    }
    @discardableResult func save(_ change:(inout Options)->Void) -> Bool {
        var next=options;change(&next);next.fix()
        guard next.save() else {notice="Could not save preferences.";return false}
        options=next;return true
    }
    func changeProvider(_ j:Int,connected:Bool?=nil,paused:Bool?=nil) {
        guard save({o in
            if j==0 {if let connected {o.connectedCodex=connected;if !connected {o.codex=false}};if let paused {o.pauseCodex=paused}}
            else {if let connected {o.connectedClaude=connected;if !connected {o.claude=false}};if let paused {o.pauseClaude=paused}}
        }) else {return}
        values[j]=Sample();previous[j]=nil;ruleBaseline[j]=Sample();barReset[j]=nil;lastNotification[j]=nil
        if j==0 {next=0} else {claudeNext=0}
        if let error=Warmup.apply(options,providers:[j==0 ? "codex" : "claude"]) {notice=error}
        refresh();place()
    }
    // Daily background check; installing always needs a click.
    func checkUpdates(manual:Bool) {
        if checking {return}
        checking=true
        updateStatus="Checking for updates…"
        DispatchQueue.global(qos:.utility).async {
            let result=Result{try Updater.check()}
            DispatchQueue.main.async {
                self.checking=false
                switch result {
                case .success(let m):
                    self.save{$0.lastCheck=timestamp()}
                    if let m,manual || m.version != self.options.skipVersion {
                        self.available=m
                        self.updateStatus="Version \(m.version) is available"
                        if !manual {
                            let msg=UNMutableNotificationContent()
                            msg.title="AgentPulse \(m.version) is available"
                            msg.body="Right-click AgentPulse › Install update to install it."
                            UNUserNotificationCenter.current().add(UNNotificationRequest(identifier:"update-\(m.version)",content:msg,trigger:nil),withCompletionHandler:nil)
                        }
                    } else if let m {self.available=nil;self.updateStatus="Version \(m.version) skipped"}
                    else {self.available=nil;self.updateStatus="Up to date · checked "+Date().formatted(date:.omitted,time:.shortened)}
                case .failure(let e):
                    self.updateStatus="Couldn't check for updates · "+e.localizedDescription
                    // Retry in an hour rather than a day after a network failure.
                    if !manual {self.save{$0.lastCheck=timestamp()-86400+3600}}
                }
            }
        }
    }
    func installUpdate() {
        guard let m=available,let mac=m.mac else {return}
        let alert=NSAlert()
        alert.messageText="Install AgentPulse \(m.version) and restart?"
        alert.informativeText=(m.notes ?? "")+"\n\nThe download is checked against the signed release before it replaces this copy."
        alert.addButton(withTitle:"Install & restart")
        alert.addButton(withTitle:"Later")
        NSApp.activate(ignoringOtherApps:true)
        guard alert.runModal() == .alertFirstButtonReturn else {return}
        updateStatus="Downloading and verifying \(m.version)…"
        DispatchQueue.global(qos:.userInitiated).async {
            let result=Result{try Updater.install(Updater.download(mac))}
            DispatchQueue.main.async {
                switch result {
                case .success: NSApp.terminate(nil)
                case .failure(let e):
                    self.updateStatus="Update failed · "+e.localizedDescription
                    let a=NSAlert()
                    a.messageText="AgentPulse could not update"
                    a.informativeText=e.localizedDescription
                    a.runModal()
                }
            }
        }
    }
    func skipUpdate() { if let m=available {save{$0.skipVersion=m.version};available=nil;updateStatus="Version \(m.version) skipped"} }
    func applySchedule(_ changes:Options) -> Bool {
        if changes.startOn && !changes.days.contains(true) {notice="Choose at least one weekday.";return false}
        if changes.scheduleAction=="message" {
            let message=changes.message.trimmingCharacters(in:.whitespacesAndNewlines)
            let pattern="^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$"
            if message.isEmpty || message.hasPrefix("-") || message.count>200 ||
                (changes.connectedCodex && changes.codexModel.range(of:pattern,options:.regularExpression)==nil) ||
                (changes.connectedClaude && changes.claudeModel.range(of:pattern,options:.regularExpression)==nil) {
                notice="Enter a valid first message and model name.";return false
            }
        }
        let prior=options
        guard save({o in
            o.startOn=changes.startOn;o.scheduleAction=changes.scheduleAction;o.time=changes.time;o.days=changes.days
            o.codex=changes.codex;o.claude=changes.claude;o.message=changes.message
            o.codexModel=changes.codexModel;o.claudeModel=changes.claudeModel
            o.scheduleRevision=UUID().uuidString
        }) else {return false}
        if let problem=Warmup.apply(options) {
            let restored=save{$0=prior}
            let registration=restored ? Warmup.apply(prior) : "Could not restore preferences"
            notice=([problem,registration].compactMap{$0}).joined(separator:" · ")
            return false
        }
        notice=options.startOn ? "Schedule saved." : "Schedule is off."
        return true
    }
    func runNow(_ provider:String) {
        if options.scheduleAction=="reminder" {
            deliver(provider=="claude" ? 1 : 0,"Sample · scheduled reminder",identifier:"preview-schedule-\(timestamp())")
            notice="Reminder preview requested.";return
        }
        let alert=NSAlert()
        alert.messageText="Send \"\(options.message)\" to \(provider=="claude" ? "Claude" : "Codex") now?"
        alert.informativeText="This starts a 5-hour window and uses a little of your allowance."
        alert.addButton(withTitle:"Send")
        alert.addButton(withTitle:"Cancel")
        guard alert.runModal() == .alertFirstButtonReturn,let bin=Bundle.main.executablePath else {return}
        notice="Sending to \(provider)…"
        DispatchQueue.global(qos:.userInitiated).async {
            let (_,out)=Updater.run(bin,["--warmup",provider,String(profile),"now"])
            let text=String(decoding:out,as:UTF8.self).trimmingCharacters(in:.whitespacesAndNewlines)
            DispatchQueue.main.async {self.notice=text.isEmpty ? "Failed · no result" : text;self.next=0;self.claudeNext=0;self.refresh()}
        }
    }
}

extension Color { init(hex:UInt32) { self.init(red:Double(hex>>16&255)/255,green:Double(hex>>8&255)/255,blue:Double(hex&255)/255) } }
// Image("name") only searches asset catalogs; build.sh ships loose SVGs in Resources.
// shortcut: NSImage reads SVG only on macOS 14+, so macOS 13 shows the tile with an initial instead of the logo.
let logos=["codex","claude"].map{Bundle.main.url(forResource:$0,withExtension:"svg").flatMap{NSImage(contentsOf:$0)}}
struct Tile: View {
    var j:Int
    var size:CGFloat
    var body:some View {
        Group {
            if let logo=logos[j] {Image(nsImage:logo).resizable().renderingMode(.template).aspectRatio(contentMode:.fit)}
            else {Text(j==0 ? "C" : "A").font(.system(size:size*0.7,weight:.bold))}
        }.foregroundStyle(j==0 ? Color(hex:0x7A64D8) : Color(hex:0xC45D42)).frame(width:size,height:size)
    }
}
func barTests(_ check:(Bool,String)->Void) {
    let now=1_000_000
    func level(_ v:Double?,_ limit:Int=10) -> Level { Level.of(v,limit:limit) }
    check(level(10) == .critical && level(11) == .low && level(30) == .low && level(31) == .ok && level(nil) == .none && level(35,40) == .critical,"allowance levels")
    var w=WidgetPreferences();w.clock12=true
    let fresh=Slot.make(Meter(remaining:0,reset:now+360,seen:now),limit:10,widget:w,note:nil,now:now)
    check(fresh.value=="0%" && fresh.countdown=="6m" && fresh.level == .critical && !fresh.stale,"empty allowance slot")
    let old=Slot.make(Meter(remaining:50,reset:now+360,seen:now-901),limit:10,widget:w,note:nil,now:now)
    check(old.value=="50%" && old.stale,"last value is kept and dimmed inside its window")
    check(Slot.make(Meter(remaining:50,reset:now,seen:now-60),limit:10,widget:w,note:"Offline",now:now)==Slot(note:"Offline"),"value dropped once its window has reset")
    check(Model.order([0,1],"codex",[50,10])==[0,1] && Model.order([0,1],"claude",[50,10])==[1,0] &&
          Model.order([0,1],"lowest",[50,10])==[1,0] && Model.order([0,1],"lowest",[nil,10])==[1,0] && Model.order([0,1],"lowest",[10,10])==[0,1],"provider order")
    // Saved 0.6 preferences: four custom rows and rings still load, and survive a save for a rollback.
    let legacy="{\"maxRows\":4,\"maxHeight\":40,\"clock12\":true,\"bold\":true,\"crisp\":true,\"tabular\":true,\"names\":false,\"hideLogo\":false,\"rings\":true,\"weeklyRing\":false,\"weekly\":true,\"countdown\":true,\"indicator\":true,\"hover\":true,\"locked\":false,\"topmost\":true,\"fill\":\"pulse\",\"fillUsesAlert\":false,\"fillThreshold\":20,\"fillColor\":16748188,\"tint\":\"allowance\",\"priority\":\"allowance\",\"theme\":\"system\",\"layoutVersion\":1,\"layoutRows\":[[\"icon\",\"quota\"],[\"reset\"],[\"pace\"],[\"name\"]]}"
    var loaded=try? JSONDecoder().decode(WidgetPreferences.self,from:Data(legacy.utf8));loaded?.fix()
    let saved=loaded.flatMap{try? JSONEncoder().encode($0)}.flatMap{try? JSONSerialization.jsonObject(with:$0) as? Map}
    check(saved?["maxRows"] as? Int==4 && (saved?["layoutRows"] as? [[String]])?.count==4 && saved?["weeklyRing"] as? Bool==false && saved?["fillThreshold"] as? Int==20,"0.6 layout values survive for a rollback")
    check(loaded?.layout=="window" && loaded?.lineBars=="inline" && loaded?.menuStyle=="stacked" && loaded?.order=="codex","new layout defaults")
    var bad=WidgetPreferences();bad.layout="x";bad.lineBars="x";bad.menuStyle="x";bad.order="x";bad.fix()
    check(bad.layout=="window" && bad.lineBars=="inline" && bad.menuStyle=="stacked" && bad.order=="codex","unknown layout values repaired")
    // Drawn sizes, with both providers at 100% as the widest case.
    let m=Model();m.options=Options();m.options.widget.fix()
    let t=timestamp()
    for j in 0..<2 {m.values[j].short=Meter(remaining:100,reset:t+17990,seen:t);m.values[j].week=Meter(remaining:100,reset:t+600000,seen:t)}
    func width<V:View>(_ v:V) -> CGFloat { NSHostingView(rootView:v).fittingSize.width }
    for style in ["stacked","five","lowest"] {m.options.widget.menuStyle=style;let x=width(MenuStrip(model:m));check(x>20 && x<=(style=="five" ? 130 : 100),"menu bar width \(style): \(Int(x)) pt")}
    for layout in ["window","headline"] {
        m.options.widget.layout=layout
        for h in [24.0,33,34,45,64,112] {
            let widths=(0..<BarStrip.details).map{width(BarStrip(model:m,height:h,detail:$0))}
            let fits=NSHostingView(rootView:BarStrip(model:m,height:h)).fittingSize.height
            check(zip(widths,widths.dropFirst()).allSatisfy{$0>=$1} && fits==h,"\(layout) at \(Int(h)) pt narrows step by step: \(widths.map{Int($0)})")
        }
    }
    m.values[1]=Sample();m.claudeStatus=ClaudeStatus(outcome:.expired)
    check(m.slot(1).note=="Sign in" && m.problem(1) && !m.problem(0) && m.summary(1).contains("sign in"),"expired sign-in shown")
    m.claudeStatus=ClaudeStatus(outcome:.ok,noWindow:true)
    check(m.slot(1).note=="No window" && !m.problem(1),"no window is not a problem")
}
// Every Claude usage outcome and the renewal rules, with a fake sign-in, server and CLI.
func claudeTests(_ check:(Bool,String)->Void) {
    let reset="2099-01-01T00:00:00Z"
    func body(_ s:String) -> Data { Data(s.utf8) }
    let good=body("{\"five_hour\":{\"utilization\":10.0,\"resets_at\":\"\(reset)\"},\"seven_day\":{\"utilization\":2.0,\"resets_at\":\"\(reset)\"}}")
    let idle=body("{\"five_hour\":{\"utilization\":0.0,\"resets_at\":null},\"seven_day\":{\"utilization\":2.0,\"resets_at\":\"2099-01-01T00:00:00.123Z\"}}")
    func outcome(_ h:Int?,_ d:Data?=nil) -> ClaudeStatus.Outcome { ClaudeCheck.classify(h,d).0.outcome }
    check(outcome(200,good) == .ok && !ClaudeCheck.classify(200,good).0.noWindow,"Claude reading accepted")
    let none=ClaudeCheck.classify(200,idle)
    check(none.0.outcome == .ok && none.0.noWindow && none.1?["seven_day"] != nil && none.0.brief=="No window","missing 5-hour reset means no window, weekly kept")
    check(outcome(401) == .expired && outcome(429) == .rateLimited && outcome(503) == .server && outcome(nil) == .offline &&
          outcome(403) == .unexpected && outcome(200,body("<html>")) == .unexpected && outcome(200,body("{}")) == .unexpected,"Claude failure reasons")
    let limited=ClaudeStatus(outcome:.rateLimited)
    check(limited.wait(failures:1)==180 && limited.wait(failures:2)==360 && limited.wait(failures:9)==900 && ClaudeStatus(outcome:.offline).wait(failures:9)==180,"Claude retry backoff")
    var last=Sample();last.short=Meter(remaining:40,reset:1000,seen:0)
    check(ClaudeCheck.windowRunning(last,now:999) && !ClaudeCheck.windowRunning(last,now:1000) && !ClaudeCheck.windowRunning(nil,now:0),"renewal only inside a known window")
    last.week=Meter(remaining:0,reset:5000,seen:0)
    check(!ClaudeCheck.windowRunning(last,now:999),"no renewal at the weekly limit")
    // tokens: what each sign-in read returns, the last one repeating. Only "new" is accepted by the fake server.
    func scenario(_ tokens:[String?],allow:Bool,manual:Bool=false,renew:Bool?=true,memory:String?=nil,status:Int=401) -> (ClaudeStatus.Outcome,Int,String?) {
        var reads=0,sent=0,saved=memory
        let run=ClaudeCheck(token:{defer {reads+=1};return tokens[min(reads,tokens.count-1)]},
                            request:{$0=="new" ? (200,good) : (status,nil)},
                            renew:{reserve in if renew==nil {return nil};reserve();sent+=1;return renew},
                            attempted:{saved},remember:{saved=$0}).run(allowRenewal:allow,manual:manual)
        return (run.0.outcome,sent,saved)
    }
    let mark=ClaudeCheck.mark("old")
    check(scenario(["old","old","new"],allow:true)==(.ok,1,mark),"expired sign-in renewed once inside a window")
    check(scenario(["old"],allow:false)==(.expired,0,nil),"no window or unknown window: nothing sent")
    check(scenario(["old","new"],allow:true)==(.ok,0,nil),"already renewed by Claude Code: nothing sent")
    check(scenario(["old"],allow:true,memory:mark)==(.expired,0,mark),"second 401 after an attempt: nothing sent, also after a restart")
    check(scenario(["old"],allow:true,renew:false)==(.expired,1,mark),"failed or timed-out renewal is remembered")
    check(scenario(["old"],allow:true)==(.expired,1,mark),"clean CLI exit without a new sign-in is not success")
    check(scenario(["old"],allow:true,renew:nil)==(.expired,0,nil),"first message holds the lock or CLI is missing: no attempt used")
    check(scenario(["old","old","new"],allow:false,manual:true,memory:mark)==(.ok,1,mark),"Renew sign-in works after a failed attempt")
    for code in [429,500,403] {check(scenario(["old"],allow:true,status:code).1==0,"HTTP \(code) never sends a message")}
    check(scenario([nil],allow:true)==(.signedOut,0,nil),"signed out: nothing sent")
    check(mark.count==16 && !mark.contains("old"),"attempt memory holds no token")
}
// --selftest: checks the update verification, version and URL rules, schedule skips and LaunchAgent plist without network or quota.
func selftest() -> Never {
    var failed=0
    func check(_ ok:Bool,_ name:String) { print((ok ? "PASS " : "FAIL ")+name); if !ok {failed+=1} }
    var widget=WidgetPreferences()
    barTests(check)
    let midnight=Date(timeIntervalSince1970:0), utc=TimeZone(secondsFromGMT:0)!
    check(widget.clock(midnight,timeZone:utc)=="00:00","24-hour reset clock")
    widget.clock12=true
    check(widget.clock(midnight,timeZone:utc)=="12:00 AM" && widget.clock(midnight.addingTimeInterval(43200),timeZone:utc)=="12:00 PM","12-hour reset clock boundaries")
    widget.showUsed=true
    check(widget.percent(34)=="66%" && widget.percent(-1)=="100%" && widget.percent(nil)=="—","used display and unavailable state")
    check(WidgetPreferences.duration(169200)=="1d 23h" && WidgetPreferences.duration(1860)=="31m" && WidgetPreferences.duration(7500)=="2h 5m" && WidgetPreferences.duration(20)=="<1m","compact reset wording")
    let alertTime=10_000
    let oldWeek=Meter(remaining:30,reset:alertTime+600,seen:alertTime-30)
    let newWeek=Meter(remaining:22,reset:alertTime+600,seen:alertTime)
    let lowRule=QuotaRule(window:"weekly",value:25)
    check(lowRule.applies(1,weekly:true) && !lowRule.applies(1,weekly:false) &&
          lowRule.triggered(oldWeek,newWeek,at:alertTime),"custom weekly threshold")
    let resetRule=QuotaRule(kind:"reset",window:"weekly")
    let nextWeek=Meter(remaining:90,reset:alertTime+9200,seen:alertTime+601)
    check(!resetRule.triggered(newWeek,nextWeek,at:alertTime) &&
          resetRule.triggered(newWeek,nextWeek,at:alertTime+601),"confirmed weekly reset")
    let temp=FileManager.default.temporaryDirectory.appendingPathComponent("AgentPulse-alert-test-"+UUID().uuidString)
    try? FileManager.default.createDirectory(at:temp,withIntermediateDirectories:true)
    let testLedger=LocalAlertLedger(file:temp.appendingPathComponent("rules.json"))
    check(!testLedger.claim("rule",until:alertTime+600,source:"source",now:alertTime,cooldown:0,silent:true) &&
          !testLedger.claim("rule",until:alertTime+600,source:"source",now:alertTime+1,cooldown:0,silent:false) &&
          testLedger.claim("second",until:alertTime+600,source:"source",now:alertTime+1,cooldown:0,silent:false),
          "quiet alerts stay deduplicated")
    try? FileManager.default.removeItem(at:temp)
    var registration=Options()
    check(Warmup.matches(registration,registration:""),"legacy schedule registration")
    registration.scheduleRevision=UUID().uuidString
    check(!Warmup.matches(registration,registration:"") && Warmup.matches(registration,registration:registration.scheduleRevision),
          "stale job cannot run updated settings")
    let k=P256.Signing.PrivateKey(), pub=k.publicKey
    func manifest(_ v:String,url:String=Updater.repo+"releases/download/v9.9.9/AgentPulse-9.9.9.dmg") -> Data {
        Data("{\"version\":\"\(v)\",\"notes\":\"n\",\"published\":\"2026-12-17T00:00:00Z\",\"win\":{\"url\":\"x\",\"sha256\":\"00\",\"size\":1},\"mac\":{\"url\":\"\(url)\",\"sha256\":\"00\",\"size\":1}}".utf8)
    }
    func sign(_ d:Data) -> Data { try! k.signature(for:d).rawRepresentation }
    let good=manifest("0.4.1"), sig=sign(good)
    check(Updater.key.rawRepresentation.count==64,"built-in public key loads")
    check(Updater.verify(good,sig,pub),"signature accepted")
    var tampered=good; tampered[tampered.count-3]^=1
    check(!Updater.verify(tampered,sig,pub),"tampered manifest rejected")
    check(!Updater.verify(good,sig.prefix(63),pub),"truncated signature rejected")
    check(!Updater.verify(good,Data(base64Encoded:sig.base64EncodedString())!.dropFirst(),pub),"shifted signature rejected")
    check(!Updater.verify(good,sig,Updater.key),"signature from another key rejected")
    // "error" when accept() throws, "none" when it returns nil (up to date), else the accepted version.
    func outcome(_ d:Data,_ s:Data,_ current:String="0.4.0") -> String { do {return try Updater.accept(d,s,key:pub,current:current)?.version ?? "none"} catch {return "error"} }
    check(outcome(good,sig)=="0.4.1","newer signed manifest accepted")
    check(outcome(tampered,sig)=="error","accept() rejects a tampered manifest")
    check(outcome(good,sig.prefix(63))=="error","accept() rejects a truncated signature")
    let old=manifest("0.3.9")
    check(outcome(old,sign(old))=="none","downgrade ignored")
    check(outcome(good,sig,"0.4.1")=="none","same version ignored")
    check(Updater.newer("0.4.10","0.4.9") && Updater.newer("1.0","0.9.9") && !Updater.newer("0.4.0","0.4") && !Updater.newer("0.3.9","0.4.0") && !Updater.newer("x","0.1"),"version comparison")
    let big=Data(repeating:32,count:65537)
    check(outcome(big,sign(big))=="error","manifest over 64 KB rejected")
    check(Updater.allowed(Updater.repo+"releases/download/v0.4.1/AgentPulse-0.4.1.dmg"),"release URL allowed")
    check(Updater.allowed(Updater.oldRepo+"releases/download/v0.7.1/AgentPulse-0.7.1.dmg"),"release URL from before the move allowed")
    for bad in ["http://github.com/mehedee-hasan/agent-pulse-releases/releases/download/v1/A.dmg",
                "https://github.com/mehedee-hasan/agent-pulse/releases/download/v1/A.dmg",
                "https://github.com/mehedee-hasan/agent-pulse-releases.evil.com/releases/download/v1/A.dmg",
                "https://github.com/mehedee/agent-pulse-releases.evil.com/releases/download/v1/A.dmg",
                "https://github.com/mehedee/agent-pulse/releases/download/v1/A.dmg",
                Updater.repo+"releases/download/v1/A.zip",Updater.repo+"releases/download/../../x/A.dmg",
                Updater.repo+"releases/download/v1/A.dmg?x=1","https://evil.com/"+Updater.repo+"releases/download/v1/A.dmg"] {
        check(!Updater.allowed(bad),"URL rejected: "+bad)
    }
    let evil=manifest("0.5.0",url:"https://example.com/AgentPulse.dmg")
    check(outcome(evil,sign(evil))=="error","signed manifest with foreign URL rejected")
    claudeTests(check)
    // Scheduled start skips (no message is sent here).
    var o=Options(); o.startOn=true
    let cal=Calendar.current
    let monday9=cal.nextDate(after:Date(),matching:DateComponents(hour:9,minute:10,weekday:2),matchingPolicy:.nextTime)!
    check(Warmup.timeSkip(o,"claude",now:monday9,ranToday:false)==nil,"warm-up runs 10 min after the scheduled time")
    check(Warmup.timeSkip(o,"claude",now:monday9.addingTimeInterval(3600),ranToday:false) != nil,"warm-up skipped when over 60 min late")
    check(Warmup.timeSkip(o,"claude",now:monday9.addingTimeInterval(-1800),ranToday:false) != nil,"warm-up skipped before the time")
    check(Warmup.timeSkip(o,"claude",now:monday9.addingTimeInterval(5*86400),ranToday:false)=="Skipped · not a scheduled day","warm-up skipped on Saturday")
    check(Warmup.timeSkip(o,"claude",now:monday9,ranToday:true)=="Skipped · already ran today","warm-up skipped when it already ran today")
    var off=o; off.claude=false
    check(Warmup.timeSkip(off,"claude",now:monday9,ranToday:false)=="Skipped · schedule is off" && Warmup.timeSkip(Options(),"codex",now:monday9,ranToday:false)=="Skipped · schedule is off","warm-up off by default and per provider")
    var dash=Options(); dash.message="--yolo"; dash.fix()
    check(dash.message=="yolo","no flag injection through the message")
    var s=Sample(); s.short=Meter(remaining:80,reset:timestamp()+3600,seen:timestamp())
    check(Warmup.readingSkip(s)?.hasPrefix("Skipped · a window is already running")==true,"warm-up skipped while a window runs")
    s.short=Meter(remaining:100,reset:timestamp()+18000,seen:timestamp()); s.week=Meter(remaining:0,reset:timestamp()+86400,seen:timestamp())
    check(Warmup.readingSkip(s)=="Skipped · weekly limit reached","warm-up skipped at the weekly limit")
    s.week=Meter(remaining:40,reset:timestamp()+86400,seen:timestamp())
    check(Warmup.readingSkip(s)==nil && Warmup.readingSkip(Sample())==nil,"warm-up allowed with a full window or no reading")
    o.days=[true,false,true,false,false,false,true]; o.time="07:45"
    let plist=(try? Warmup.plist("codex",o,binary:"/Applications/AgentPulse.app/Contents/MacOS/AgentPulse")).flatMap{try? PropertyListSerialization.propertyList(from:$0,format:nil) as? Map}
    let times=plist?["StartCalendarInterval"] as? [[String:Int]] ?? []
    check(times.map{$0["Weekday"]!}==[1,3,7] && times.allSatisfy{$0["Hour"]==7 && $0["Minute"]==45},"LaunchAgent calendar entries")
    check((plist?["ProgramArguments"] as? [String])?.suffix(3)==["--warmup","codex",String(profile)] && plist?["Label"] as? String=="local.agentpulse.warmup.codex.\(profile)","LaunchAgent arguments")
    // Appearance migration and numerical rules use deterministic clock values.
    let legacy=try? JSONDecoder().decode(Options.self,from:Data("{\"autoUpdate\":false}".utf8))
    check(legacy?.visibleAgents==[0,1] && legacy?.fontScale==100 && legacy?.showBars==true,"legacy appearance defaults")
    var appearance=Options(); appearance.fontScale=190; appearance.showCodex=false; appearance.showClaude=false
    appearance.fix()
    check(appearance.fontScale==120 && appearance.visibleAgents.isEmpty,"hidden providers stay hidden")
    let tick=1700000000
    check(QuotaPace.classify(Meter(remaining:43,reset:tick+15660,seen:tick),now:tick) == .atRisk &&
          QuotaPace.classify(Meter(remaining:77,reset:tick+8400,seen:tick),now:tick) == .onPace,"five-hour pace marks")
    check(QuotaPace.classify(Meter(remaining:50,reset:tick+1200,seen:tick-901),now:tick)==nil,"stale pace hidden")
    check(pace(Meter(remaining:40,reset:timestamp()+9000,seen:timestamp())).0.hasPrefix("At this pace you run out in"),"pace warns before the reset")
    check(pace(Meter(remaining:90,reset:timestamp()+3600,seen:timestamp())).0.hasPrefix("On pace"),"pace on track")
    // Dock placement: never above the Dock row, inside it, clear of the Dock's frame.
    let screen=NSRect(x:0,y:0,width:1512,height:982), medium=CGSize(width:330,height:52)
    for (band,dockWidth) in [(52.0,700.0),(42.0,500.0),(70.0,900.0),(36.0,400.0),(90.0,1300.0),(52.0,1400.0)] {
        let visible=NSRect(x:0,y:band,width:1512,height:982-band-33), dock=NSRect(x:756-dockWidth/2,y:0,width:dockWidth,height:band)
        for left in [true,false] {
            for wanted in [compactSize,medium,CGSize(width:560,height:52)] {
                let r=dockPlacement(screen:screen,visible:visible,dock:dock,left:left,wanted:wanted)
                let tag="band \(Int(band)) dock \(Int(dockWidth)) \(left ? "left" : "right") want \(Int(wanted.width))"
                check(r.maxY<=visible.minY && r.minY>=screen.minY,"in the Dock row, never above it: "+tag)
                check(r.height>=min(36,band) && r.height<=wanted.height,"strip height fits the row: "+tag)
                check(!r.intersects(dock) || r.width<=120,"no overlap with the Dock: "+tag)
                check(left ? r.minX==8 : r.maxX==screen.maxX-8,"in the chosen corner: "+tag)
            }
        }
    }
    let row=NSRect(x:0,y:52,width:1512,height:897)
    check(dockPlacement(screen:screen,visible:row,dock:NSRect(x:406,y:0,width:700,height:52),left:true,wanted:medium).size==CGSize(width:330,height:46),"medium fits a 52pt row as 330×46")
    check(dockPlacement(screen:screen,visible:row,dock:NSRect(x:256,y:0,width:1000,height:52),left:true,wanted:medium).width==240,"a narrow corner caps the width")
    check(dockPlacement(screen:screen,visible:row,dock:NSRect(x:126,y:0,width:1260,height:52),left:false,wanted:medium).width==120,"120pt minimum")
    check(fittingDetail([500,400,300,200],in:350)==2 && fittingDetail([500,400],in:900)==0 && fittingDetail([500,400],in:100)==1,"details drop until the bar fits")
    let small=NSRect(x:0,y:40,width:1512,height:909), large=NSRect(x:0,y:80,width:1512,height:869)
    func tall(_ v:NSRect) -> CGFloat { dockPlacement(screen:screen,visible:v,dock:nil,left:true,wanted:CGSize(width:300,height:70)).height }
    check(tall(small)==36 && tall(large)==70 && tall(small)==36,"saved size returns when the Dock grows back")
    let hidden=dockPlacement(screen:screen,visible:NSRect(x:0,y:4,width:1512,height:945),dock:nil,left:false,wanted:medium)
    check(hidden.minY==4 && hidden.height==52 && hidden.maxX==1504,"auto-hidden Dock: bottom edge, strip height")
    let side=dockPlacement(screen:screen,visible:NSRect(x:70,y:0,width:1442,height:949),dock:nil,left:true,wanted:tallSize)
    check(side.minY==8 && side.height==52 && side.minX==78,"Dock on a side: bottom corner, strip height, 8pt up")
    print(failed==0 ? "selftest passed" : "selftest FAILED: \(failed)")
    exit(failed==0 ? 0 : 1)
}
if args.contains("--selftest") {selftest()}
if let i=args.firstIndex(of:"--warmup") {
    let provider=args.count>i+1 ? args[i+1] : ""
    guard ["claude","codex"].contains(provider) else {print("usage: AgentPulse --warmup claude|codex <profile> [now]");exit(2)}
    let registration=args.count>i+3 ? args[i+3] : ""
    print(Warmup.run(provider,manual:registration=="now",registration:registration))
    exit(0)
}

let app=NSApplication.shared
app.setActivationPolicy(.accessory)
// --snapshot <dir>: renders every layout with sample readings to PNGs in light and dark, for checking visuals without touching the desktop.
if let i=args.firstIndex(of:"--snapshot"),args.count>i+1 {
    let m=Model(), now=timestamp()
    m.values[0].short=Meter(remaining:0,reset:now+390,seen:now-60); m.values[0].week=Meter(remaining:25,reset:now+270000,seen:now-60)
    m.values[1].short=Meter(remaining:90,reset:now+3500,seen:now-120); m.values[1].week=Meter(remaining:98,reset:now+500000,seen:now-120)
    for (theme,look) in [("light",NSAppearance.Name.aqua),("dark",.darkAqua)] {
        func shot<V:View>(_ name:String,_ v:V) {
            let inner=NSHostingView(rootView:v.padding(16).background(Color(nsColor:.windowBackgroundColor)))
            let w=NSWindow(contentRect:NSRect(origin:.zero,size:inner.fittingSize),styleMask:.borderless,backing:.buffered,defer:false)
            w.appearance=NSAppearance(named:look);w.contentView=inner
            RunLoop.main.run(until:Date().addingTimeInterval(0.2))
            guard let rep=inner.bitmapImageRepForCachingDisplay(in:inner.bounds) else {return}
            inner.cacheDisplay(in:inner.bounds,to:rep)
            try? rep.representation(using:.png,properties:[:])?.write(to:URL(fileURLWithPath:args[i+1]).appendingPathComponent("\(name)-\(theme).png"))
        }
        func with(_ change:(inout Options)->Void) -> Model { m.options=Options();m.options.widget.clock12=true;m.options.widget.fix();change(&m.options);return m }
        for h in [28,40,45,64] {shot("bar-\(h)",BarStrip(model:with{_ in},height:CGFloat(h)))}
        for d in 1..<BarStrip.details {shot("bar-40-detail\(d)",BarStrip(model:with{_ in},height:40,detail:d))}
        shot("bar-edge",BarStrip(model:with{$0.widget.lineBars="edge"},height:40))
        shot("bar-headline",BarStrip(model:with{$0.widget.layout="headline"},height:40))
        for s in ["stacked","five","lowest"] {shot("menu-"+s,MenuStrip(model:with{$0.widget.menuStyle=s}))}
        shot("details",Details(model:with{_ in}).frame(width:350))
        m.claudeStatus=ClaudeStatus(outcome:.expired,http:401);let kept=m.values[1];m.values[1]=Sample()
        shot("details-expired",Details(model:with{_ in}).frame(width:350));shot("bar-expired",BarStrip(model:m,height:40));shot("menu-expired",MenuStrip(model:m))
        m.values[1]=kept;m.claudeStatus=nil
    }
    exit(0)
}
let model=Model()
// Double-click anywhere on the strip toggles the tall flyout (a click on a ring already toggles it once per click).
final class Host<V:View>: NSHostingView<V> {
    override func mouseDown(with e:NSEvent) {
        super.mouseDown(with:e)
        if e.clickCount==2,model.placement != .menuBar,window?.title=="AgentPulse" {model.showFlyout(!model.flyout)}
    }
    override func acceptsFirstMouse(for e:NSEvent?) -> Bool { true }
    override func rightMouseDown(with e:NSEvent) { NSMenu.popUpContextMenu(appMenu(),with:e,for:self) }
}
let panel=NSPanel(contentRect:NSRect(origin:.zero,size:model.size),styleMask:[.borderless,.nonactivatingPanel],backing:.buffered,defer:false)
panel.title="AgentPulse"
panel.isOpaque=false
panel.backgroundColor = .clear
panel.hasShadow=true
panel.level = .floating
panel.hidesOnDeactivate=false
panel.collectionBehavior=[.canJoinAllSpaces,.ignoresCycle]
let host=Host(rootView:Widget(model:model))
host.sizingOptions=[]
panel.contentView=host
var statusItem:MenuBarItem?
var settingsWindow:NSWindow?
func openSettings(tab:SettingsTab = .appearance){
    let w=settingsWindow ?? NSWindow(contentRect:NSRect(x:0,y:0,width:728,height:650),styleMask:[.titled,.closable,.resizable],backing:.buffered,defer:false)
    w.minSize=NSSize(width:560,height:425)
    w.title="AgentPulse Settings"
    w.isReleasedWhenClosed=false
    w.contentView=NSHostingView(rootView:SettingsView(model:model,tab:tab))
    if settingsWindow==nil {w.center()}
    settingsWindow=w
    NSApp.activate(ignoringOtherApps:true)
    w.makeKeyAndOrderFront(nil)
}
// The Dock's screen is the one whose visible frame is raised above its bottom edge, or inset at a side.
func dockScreen() -> NSScreen? {
    NSScreen.screens.first(where:{$0.visibleFrame.minY>$0.frame.minY+4})
        ?? NSScreen.screens.first(where:{$0.visibleFrame.minX>$0.frame.minX || $0.visibleFrame.maxX<$0.frame.maxX}) ?? NSScreen.main
}
func place(){
    let theme=model.options.widget.theme
    let appearance:NSAppearance.Name?=theme=="system" ? nil : (theme=="light" ? .aqua : .darkAqua)
    if NSApp.appearance?.name != appearance {NSApp.appearance=appearance.flatMap(NSAppearance.init(named:))}
    if model.placement == .menuBar || model.options.barHidden || model.options.visibleAgents.isEmpty {
        panel.orderOut(nil)
        if statusItem==nil {statusItem=MenuBarItem()}
        statusItem?.fit()
        return
    }
    if let item=statusItem {item.close();NSStatusBar.system.removeStatusItem(item.item);statusItem=nil}
    guard let screen=dockScreen() else {return}
    let frame:NSRect
    if model.placement == .floating {
        let origin=model.floatingOrigin
        let selected=NSScreen.screens.first{ candidate in origin.map{candidate.frame.contains($0)} ?? false }
        let area=(selected ?? NSScreen.main ?? screen).visibleFrame.insetBy(dx:4,dy:4)
        let requested=model.clamp(model.size)
        let size=CGSize(width:min(area.width,requested.width),height:min(area.height,requested.height))
        let point=origin ?? NSPoint(x:area.maxX-size.width-12,y:area.minY+12)
        frame=NSRect(x:min(max(point.x,area.minX),area.maxX-size.width),
                     y:min(max(point.y,area.minY),area.maxY-size.height),width:size.width,height:size.height)
    } else {
        // The bar is as wide as its content, dropping details until it fits beside the Dock.
        let left=model.placement == .dockLeft, dock=dockBounds(screen)
        let height=min(CGFloat(model.options.widget.maxHeight),dockHeightLimit(screen:screen.frame,visible:screen.visibleFrame))
        let widths=(0..<BarStrip.details).map{ceil(NSHostingView(rootView:BarStrip(model:model,height:height,detail:$0)).fittingSize.width)}
        let detail=fittingDetail(widths,in:dockCorner(screen:screen.frame,visible:screen.visibleFrame,dock:dock,left:left))
        if model.detail != detail {model.detail=detail}
        frame=dockPlacement(screen:screen.frame,visible:screen.visibleFrame,dock:dock,left:left,wanted:CGSize(width:widths[detail],height:height))
    }
    panel.level=model.placement == .floating && !model.options.widget.topmost ? .normal : .floating
    if model.shown != frame.size {model.shown=frame.size}
    if panel.frame != frame {panel.setFrame(frame,display:true);panel.invalidateShadow()}
    panel.orderFrontRegardless()
    placeFlyout()
}
// The flyout opens above the strip, aligned to its outer edge, and grows up and away from the screen edge.
let flyoutPanel:NSPanel={
    let p=NSPanel(contentRect:NSRect(origin:.zero,size:model.flyoutSize),styleMask:[.borderless,.nonactivatingPanel],backing:.buffered,defer:false)
    p.title="AgentPulse details"
    p.isOpaque=false
    p.backgroundColor = .clear
    p.hasShadow=true
    p.level = .floating
    p.hidesOnDeactivate=false
    p.collectionBehavior=[.canJoinAllSpaces,.ignoresCycle]
    let v=Host(rootView:Flyout(model:model))
    v.sizingOptions=[]
    p.contentView=v
    return p
}()
func placeFlyout(){
    guard model.flyout,model.placement != .menuBar,let screen=panel.screen ?? NSScreen.main else {flyoutPanel.orderOut(nil);return}
    let v=screen.visibleFrame, s=model.flyoutSize, a=panel.frame
    let x=model.placement == .dockLeft ? a.minX : a.maxX-s.width
    let frame=NSRect(x:x.clamped(v.minX+4,v.maxX-s.width-4),y:min(a.maxY+8,v.maxY-s.height-4),width:s.width,height:s.height)
    if flyoutPanel.frame != frame {flyoutPanel.setFrame(frame,display:true);flyoutPanel.invalidateShadow()}
    flyoutPanel.orderFrontRegardless()
}
// A click in another app closes the flyout (clicks in AgentPulse's own panels are not reported here).
NSEvent.addGlobalMonitorForEvents(matching:[.leftMouseDown,.rightMouseDown]){_ in if model.flyout {model.showFlyout(false)}}
func setPlacement(_ p:Placement){
    UserDefaults.standard.set(p.rawValue,forKey:placementKey)
    model.placement=p
    model.size=model.savedSize()
    if p == .menuBar {model.flyout=false}
    place()
}
// Opening the app again always leads to Settings, also when macOS hides the menu bar item beside the notch.
final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationShouldHandleReopen(_ sender:NSApplication,hasVisibleWindows:Bool) -> Bool {openSettings();return false}
}
let appDelegate=AppDelegate()
app.delegate=appDelegate
place()
NotificationCenter.default.addObserver(forName:NSApplication.didChangeScreenParametersNotification,object:nil,queue:.main){_ in place()}
// Keeps the LaunchAgents pointing at this copy of the app after an update or a move.
if model.options.startOn {_=Warmup.apply(model.options)}
model.refresh()
// Re-placing on each tick also follows Dock resizes, which post no screen-change notification.
Timer.scheduledTimer(withTimeInterval:15,repeats:true){_ in model.refresh();place()}
app.run()
