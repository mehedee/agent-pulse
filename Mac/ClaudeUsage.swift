import CryptoKit
import Foundation

// Why the last Claude reading succeeded or failed. Only the outcome, HTTP status and time are saved, never the token or response.
struct ClaudeStatus: Codable, Equatable {
    enum Outcome: String, Codable { case ok, expired, signedOut, rateLimited, offline, server, unexpected }
    var outcome:Outcome
    var http=0
    var at=0
    var noWindow=false
    static let file=root.appendingPathComponent("claude-status.json")
    static func load() -> ClaudeStatus? { try? JSONDecoder().decode(Self.self,from:Data(contentsOf:file)) }
    func save() { try? JSONEncoder().encode(self).write(to:Self.file,options:.atomic) }
    // Short text for the bar; nil when there is nothing to explain.
    var brief:String? {
        switch outcome {
        case .ok:return noWindow ? "No window" : nil
        case .expired,.signedOut:return "Sign in"
        case .offline:return "Offline"
        case .rateLimited,.server,.unexpected:return "Unavailable"
        }
    }
    var detail:String {
        switch outcome {
        case .ok:return noWindow ? "No active 5-hour window" : "Connected"
        case .expired:return "Claude sign-in expired"
        case .signedOut:return "Claude Code is not signed in"
        case .rateLimited:return "Claude is limiting usage checks (HTTP 429)"
        case .offline:return "Offline"
        case .server:return "Claude had a server error (HTTP \(http))"
        case .unexpected:return "Unexpected response from Claude"+(http>0 ? " (HTTP \(http))" : "")
        }
    }
    // Seconds to the next check. Repeated limits and server errors back off to 15 minutes.
    func wait(failures:Int) -> Int {
        outcome == .rateLimited || outcome == .server ? min(900,180<<min(3,max(0,failures-1))) : 180
    }
}

// The usage check and the sign-in renewal, with every outside effect passed in so --selftest can run it without network, CLI or quota.
struct ClaudeCheck {
    var token:() -> String?
    var request:(String) -> (Int?,Data?)
    // Sends one small message through the CLI, which makes Claude Code renew its own sign-in. Nil when a first message holds the lock.
    var renew:(_ reserve:() -> Void) -> Bool?
    var attempted:() -> String?
    var remember:(String) -> Void

    static func classify(_ http:Int?,_ body:Data?) -> (ClaudeStatus,Map?) {
        guard let http else {return (ClaudeStatus(outcome:.offline),nil)}
        switch http {
        case 200:
            guard let body,let usage=try? JSONSerialization.jsonObject(with:body) as? Map,
                  usage["five_hour"] != nil || usage["seven_day"] != nil else {return (ClaudeStatus(outcome:.unexpected,http:http),nil)}
            let limits=Self.limits(usage)
            return (ClaudeStatus(outcome:.ok,http:http,noWindow:limits["five_hour"]==nil),limits)
        case 401:return (ClaudeStatus(outcome:.expired,http:http),nil)
        case 429:return (ClaudeStatus(outcome:.rateLimited,http:http),nil)
        case 500...599:return (ClaudeStatus(outcome:.server,http:http),nil)
        default:return (ClaudeStatus(outcome:.unexpected,http:http),nil)
        }
    }
    // Reshaped into the status-line payload so the existing validation and snapshot path apply.
    static func limits(_ usage:Map) -> Map {
        let iso=ISO8601DateFormatter(), fraction=ISO8601DateFormatter()
        fraction.formatOptions=[.withInternetDateTime,.withFractionalSeconds]
        var limits=Map()
        for key in ["five_hour","seven_day"] {
            guard let w=usage[key] as? Map,let used=w["utilization"] as? Double,let text=w["resets_at"] as? String,
                  let at=iso.date(from:text) ?? fraction.date(from:text) else {continue}
            limits[key]=["used_percentage":used,"resets_at":Int(at.timeIntervalSince1970)]
        }
        return limits
    }
    // A renewal message must not start a new 5-hour window by itself, so the last known window has to be running still.
    static func windowRunning(_ last:Sample?,now:Int) -> Bool {
        guard let short=last?.short,short.reset>now else {return false}
        if let week=last?.week,week.reset>now,week.remaining<=0 {return false}
        return true
    }
    // One-way fingerprint, so one attempt per expired sign-in survives a restart without storing the token.
    static func mark(_ token:String) -> String { SHA256.hash(data:Data(token.utf8)).prefix(8).map{String(format:"%02x",$0)}.joined() }

    func run(allowRenewal:Bool,manual:Bool=false) -> (ClaudeStatus,Map?) {
        guard var current=token() else {return (ClaudeStatus(outcome:.signedOut),nil)}
        func check() -> (ClaudeStatus,Map?) { let (http,body)=request(current); return Self.classify(http,body) }
        var result=check()
        guard result.0.outcome == .expired else {return result}
        // Claude Code may have renewed the sign-in since the first read.
        if let newer=token(),newer != current {
            current=newer;result=check()
            guard result.0.outcome == .expired else {return result}
        }
        let id=Self.mark(current)
        guard manual || (allowRenewal && attempted() != id) else {return result}
        // Remembered before sending: an attempt with an unknown result must not be repeated.
        guard renew({remember(id)})==true,let renewed=token() else {return result}
        current=renewed
        return check()
    }
}

func claudeToken() -> String? {
    var raw=try? Data(contentsOf:fm.homeDirectoryForCurrentUser.appendingPathComponent(".claude/.credentials.json"))
    if raw==nil {
        // The security tool is already trusted by Claude Code's Keychain item, so this does not prompt.
        let (status,data)=Updater.run("/usr/bin/security",["find-generic-password","-s","Claude Code-credentials","-w"])
        guard status==0 else {return nil}
        raw=data
    }
    guard let raw,let creds=try? JSONSerialization.jsonObject(with:raw) as? Map else {return nil}
    return (creds["claudeAiOauth"] as? Map)?["accessToken"] as? String
}
// The sign-in token is sent only to api.anthropic.com and never stored by AgentPulse.
func claudeRequest(_ token:String) -> (Int?,Data?) {
    var req=URLRequest(url:URL(string:"https://api.anthropic.com/api/oauth/usage")!,timeoutInterval:15)
    req.setValue("Bearer "+token,forHTTPHeaderField:"Authorization")
    req.setValue("oauth-2025-04-20",forHTTPHeaderField:"anthropic-beta")
    let done=DispatchSemaphore(value:0)
    var result:(Int?,Data?)=(nil,nil)
    URLSession.shared.dataTask(with:req){d,r,_ in result=((r as? HTTPURLResponse)?.statusCode,d); done.signal()}.resume()
    done.wait()
    return result
}
// shortcut: undocumented endpoint and profile 0 only, because other profiles' Keychain entries are named per config dir;
// those profiles keep the status line.
@discardableResult func pollClaude(manual:Bool=false) -> ClaudeStatus {
    let identity=claudeAccountFingerprint()
    let saved=try? JSONDecoder().decode(Sample.self,from:Data(contentsOf:directSnapshot))
    if let saved,let identity,saved.account != identity {try? fm.removeItem(at:directSnapshot)}
    let last=saved?.account != nil && saved?.account==identity ? saved : nil
    let attempts=root.appendingPathComponent("claude-renewal.txt")
    let check=ClaudeCheck(token:claudeToken,request:claudeRequest,renew:{reserve in
        guard let lock=Warmup.lock("claude") else {return nil}
        defer {close(lock)}
        let o=Options.load()
        guard o.connected(1),!o.paused(1),let path=tool("claude") else {return nil}
        reserve()
        return Warmup.send("claude",path:path,message:"hi",model:o.claudeModel,timeout:60)==nil
    },attempted:{try? String(contentsOf:attempts,encoding:.utf8)},remember:{try? $0.write(to:attempts,atomically:true,encoding:.utf8)})
    let o=Options.load()
    var (status,limits)=check.run(allowRenewal:o.renewClaude && ClaudeCheck.windowRunning(last,now:timestamp()),manual:manual)
    status.at=timestamp()
    let latest=Options.load()
    guard latest.connected(1),!latest.paused(1) else {return status}
    status.save()
    guard let limits else {return status}
    var sample=Sample(limits,claude:true)
    if let identity,identity==claudeAccountFingerprint() {sample.account=identity}
    guard !sample.empty,let data=try? JSONEncoder().encode(sample) else {return status}
    let dest=sample.account==nil ? snapshot : directSnapshot
    try? data.write(to:dest,options:.atomic)
    try? fm.setAttributes([.posixPermissions:0o600],ofItemAtPath:dest.path)
    return status
}
func readClaude() -> Sample {
    func load(_ url:URL) -> Sample? { try? JSONDecoder().decode(Sample.self,from:Data(contentsOf:url)) }
    func fresh(_ s:Sample) -> Bool { s.short?.valid==true || s.week?.valid==true }
    func seen(_ s:Sample) -> Int { max(s.short?.seen ?? 0,s.week?.seen ?? 0) }
    let direct=load(directSnapshot).flatMap{$0.account==nil ? nil : $0}, line=load(snapshot)
    if let direct,fresh(direct) {return direct}
    if let line,fresh(line) {return line}
    // Neither is fresh: the newer one is still useful as a dimmed last value.
    return [direct,line].compactMap{$0}.max{seen($0)<seen($1)} ?? Sample()
}
