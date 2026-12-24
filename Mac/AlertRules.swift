import Foundation
import Darwin

struct QuotaRule: Codable, Identifiable {
    var id=UUID(), name="Low allowance", kind="low", window="short", provider="all", delivery="both"
    var enabled=true, value=10
    static let triggers=[("low","Low allowance"),("reset","Confirmed reset"),("reminder","Expected reset reminder"),
                         ("pace","High pace"),("empty","Allowance exhausted")]
    var maximum: Int {kind=="low" ? 99 : kind=="pace" ? 299 : 1440}
    var valid: Bool {
        !name.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty && name.count<=45 &&
        Self.triggers.contains{ $0.0==kind } && (1...maximum).contains(value) &&
        ["short","weekly","both"].contains(window) && ["all","codex","claude"].contains(provider) && ["both","bar","desktop"].contains(delivery)
    }
    func applies(_ agent:Int,weekly:Bool) -> Bool {
        enabled && (provider=="all" || provider==(agent==0 ? "codex" : "claude")) &&
        (window=="both" || window==(weekly ? "weekly" : "short")) && !(weekly && kind=="pace")
    }
    static func margin(_ meter:Meter?,at now:Int) -> Double {
        guard let meter,meter.remaining>0,meter.remaining<100 else {return -1}
        let rest=meter.reset-now, elapsed=18000-rest
        guard elapsed>=300 else {return -1}
        return Double(rest)-meter.remaining*Double(elapsed)/(100-meter.remaining)
    }
    private func fresh(_ meter:Meter,at now:Int) -> Bool {
        meter.reset>now && (0...900).contains(now-meter.seen)
    }
    func active(_ meter:Meter?,at now:Int,strict:Bool=false) -> Bool {
        guard let meter,fresh(meter,at:now) else {return false}
        switch kind {
        case "low":return strict ? meter.remaining<Double(value) : meter.remaining<=Double(value)
        case "empty":return meter.remaining==0
        case "pace":return Self.margin(meter,at:now)>=Double(value*60)
        default:return false
        }
    }
    func triggered(_ old:Meter?,_ meter:Meter,at now:Int) -> Bool {
        guard fresh(meter,at:now) else {return false}
        if kind=="reminder" {return meter.reset-now<=value*60}
        guard let old,meter.seen>=old.seen else {return false}
        if kind=="reset" {return old.reset<=now && meter.reset>old.reset && meter.remaining>old.remaining}
        guard old.reset==meter.reset else {return false}
        switch kind {
        case "low":return old.remaining>Double(value) && active(meter,at:now)
        case "empty":return old.remaining>0 && active(meter,at:now)
        case "pace":return Self.margin(old,at:old.seen)<Double(value*60) && active(meter,at:now)
        default:return false
        }
    }
    func message(_ meter:Meter,weekly:Bool) -> String {
        let label=weekly ? "Weekly" : "Five-hour"
        switch kind {
        case "reset":return label+" allowance restored"
        case "reminder":return label+" reset expected soon"
        case "pace":return "High pace · projected exhaustion before reset"
        default:return label+" allowance · "+meter.label+" left"
        }
    }
}

struct RuleOptions: Codable {
    var rules:[QuotaRule]?
    var quiet=false, quietStart=1320, quietEnd=480, cooldown=0, snoozeUntil=0
    mutating func fix() {
        var ids=Set<UUID>()
        rules=rules.map{Array($0.filter{$0.valid && ids.insert($0.id).inserted}.prefix(24))}
        quietStart=min(1439,max(0,quietStart));quietEnd=min(1439,max(0,quietEnd))
        cooldown=min(120,max(0,cooldown))
    }
    func muted(_ date:Date,calendar:Calendar = .current) -> Bool {
        if snoozeUntil>Int(date.timeIntervalSince1970) {return true}
        guard quiet,quietStart != quietEnd else {return false}
        let minute=calendar.component(.hour,from:date)*60+calendar.component(.minute,from:date)
        return quietStart<quietEnd ? minute>=quietStart && minute<quietEnd : minute>=quietStart || minute<quietEnd
    }
    static func defaultRules(_ threshold:Int) -> [QuotaRule] {
        [QuotaRule(value:threshold),QuotaRule(name:"Confirmed reset",kind:"reset",delivery:"desktop"),
         QuotaRule(name:"Allowance exhausted",kind:"empty")]
    }
}

// The desktop app owns this per-profile ledger. Reserve delivery before handing it to the OS.
struct LocalAlertLedger {
    let file:URL
    func claim(_ key:String,until:Int,source:String,now:Int,cooldown:Int,silent:Bool) -> Bool {
        let lock=open(file.path+".lock",O_CREAT|O_RDWR|O_EXLOCK|O_NONBLOCK,0o600)
        guard lock>=0 else {return false}
        defer {close(lock)}
        do {
            let saved:[String:Int]
            if FileManager.default.fileExists(atPath:file.path) {
                let bytes=try Data(contentsOf:file)
                guard bytes.count<262144 else {return false}
                saved=try JSONDecoder().decode([String:Int].self,from:bytes)
            } else {saved=[:]}
            var active=saved.filter{$0.value>now}
            guard active[key]==nil else {return false}
            let deliver = !silent && active[source]==nil
            active[key]=max(now+600,until)
            if deliver && cooldown>0 {active[source]=now+cooldown*60}
            try JSONEncoder().encode(active).write(to:file,options:.atomic)
            return deliver
        } catch {return false}
    }
}
