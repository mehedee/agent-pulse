// Release signing helper, run by Mac/release.sh. The private key is PKCS#8 DER, the same format release.ps1 reads.
//   swift Mac/tools/sign-release.swift keygen <key file>         creates a key and prints the public half
//   swift Mac/tools/sign-release.swift sign <key file> <file>    prints the base64 signature (raw r||s)
import CryptoKit
import Foundation

let a=CommandLine.arguments
func stop(_ s:String) -> Never { FileHandle.standardError.write(Data((s+"\n").utf8)); exit(1) }
guard a.count>2 else {stop("usage: keygen <key file> | sign <key file> <file>")}
if a[1]=="keygen" {
    let key=P256.Signing.PrivateKey()
    let fd=open(a[2],O_WRONLY|O_CREAT|O_EXCL,0o600) // never replaces a key: installed apps trust only the one they shipped with
    if fd<0 {stop("Could not create \(a[2]): "+String(cString:strerror(errno)))}
    try FileHandle(fileDescriptor:fd,closeOnDealloc:true).write(contentsOf:key.derRepresentation)
    print(key.publicKey.rawRepresentation.base64EncodedString())
} else if a[1]=="sign",a.count==4 {
    let key=try P256.Signing.PrivateKey(derRepresentation:Data(contentsOf:URL(fileURLWithPath:a[2])))
    let data=try Data(contentsOf:URL(fileURLWithPath:a[3]))
    let source=try String(contentsOfFile:"Mac/main.swift",encoding:.utf8)
    if !source.contains("\""+key.publicKey.rawRepresentation.base64EncodedString()+"\"") {stop("Signing key does not match the public key built into the app.")}
    let sig=try key.signature(for:data)
    if !key.publicKey.isValidSignature(sig,for:data) {stop("Signature self-check failed.")}
    print(sig.rawRepresentation.base64EncodedString(),terminator:"")
} else {stop("usage: keygen <key file> | sign <key file> <file>")}
