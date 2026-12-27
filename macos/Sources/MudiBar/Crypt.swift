import CryptoKit
import Foundation

/// Unix crypt(3) variants used by GL.iNet's login challenge (alg 1 = md5-crypt, 5 = sha256-crypt, 6 = sha512-crypt).
enum UnixCrypt {
    private static let itoa64 = Array("./0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz")

    private static func b64(_ b2: UInt8, _ b1: UInt8, _ b0: UInt8, _ n: Int) -> String {
        var w = (UInt32(b2) << 16) | (UInt32(b1) << 8) | UInt32(b0)
        var out = ""
        for _ in 0..<n {
            out.append(itoa64[Int(w & 0x3f)])
            w >>= 6
        }
        return out
    }

    static func crypt(password: String, salt: String, alg: Int) -> String? {
        switch alg {
        case 1: return md5(password: password, salt: salt)
        case 5: return sha(password: password, salt: salt, variant: .sha256)
        case 6: return sha(password: password, salt: salt, variant: .sha512)
        default: return nil
        }
    }

    // MARK: md5-crypt

    static func md5(password: String, salt rawSalt: String) -> String {
        let pw = Array(password.utf8)
        let salt = Array(rawSalt.utf8.prefix(8))
        let magic = Array("$1$".utf8)

        var alt = Insecure.MD5()
        alt.update(data: pw); alt.update(data: salt); alt.update(data: pw)
        let altDigest = Array(alt.finalize())

        var ctx = Insecure.MD5()
        ctx.update(data: pw); ctx.update(data: magic); ctx.update(data: salt)
        var pl = pw.count
        while pl > 0 {
            ctx.update(data: Array(altDigest.prefix(min(pl, 16))))
            pl -= 16
        }
        var i = pw.count
        while i > 0 {
            ctx.update(data: (i & 1) != 0 ? [0] : [pw.first ?? 0])
            i >>= 1
        }
        var final = Array(ctx.finalize())

        for r in 0..<1000 {
            var c = Insecure.MD5()
            if r & 1 != 0 { c.update(data: pw) } else { c.update(data: final) }
            if r % 3 != 0 { c.update(data: salt) }
            if r % 7 != 0 { c.update(data: pw) }
            if r & 1 != 0 { c.update(data: final) } else { c.update(data: pw) }
            final = Array(c.finalize())
        }

        var out = "$1$" + String(decoding: salt, as: UTF8.self) + "$"
        out += b64(final[0], final[6], final[12], 4)
        out += b64(final[1], final[7], final[13], 4)
        out += b64(final[2], final[8], final[14], 4)
        out += b64(final[3], final[9], final[15], 4)
        out += b64(final[4], final[10], final[5], 4)
        out += b64(0, 0, final[11], 2)
        return out
    }

    // MARK: sha-crypt

    enum Variant { case sha256, sha512 }

    private static func digest(_ variant: Variant, _ parts: [[UInt8]]) -> [UInt8] {
        switch variant {
        case .sha256:
            var h = SHA256(); parts.forEach { h.update(data: $0) }; return Array(h.finalize())
        case .sha512:
            var h = SHA512(); parts.forEach { h.update(data: $0) }; return Array(h.finalize())
        }
    }

    private static func repeated(_ d: [UInt8], toLength n: Int) -> [UInt8] {
        var out: [UInt8] = []
        out.reserveCapacity(n)
        while out.count < n { out.append(contentsOf: d.prefix(n - out.count)) }
        return out
    }

    static func sha(password: String, salt rawSalt: String, variant: Variant, rounds: Int = 5000) -> String {
        let p = Array(password.utf8)
        let s = Array(rawSalt.utf8.prefix(16))
        let hl = variant == .sha256 ? 32 : 64

        let b = digest(variant, [p, s, p])

        var aParts: [[UInt8]] = [p, s, repeated(b, toLength: p.count)]
        var len = p.count
        while len > 0 {
            aParts.append((len & 1) != 0 ? b : p)
            len >>= 1
        }
        let a = digest(variant, aParts)

        let dp = digest(variant, Array(repeating: p, count: p.count))
        let pBytes = repeated(dp, toLength: p.count)
        let ds = digest(variant, Array(repeating: s, count: 16 + Int(a[0])))
        let sBytes = repeated(ds, toLength: s.count)

        var c = a
        for i in 0..<rounds {
            var parts: [[UInt8]] = []
            parts.append(i & 1 != 0 ? pBytes : c)
            if i % 3 != 0 { parts.append(sBytes) }
            if i % 7 != 0 { parts.append(pBytes) }
            parts.append(i & 1 != 0 ? c : pBytes)
            c = digest(variant, parts)
        }
        _ = hl

        let prefix = variant == .sha256 ? "$5$" : "$6$"
        var out = prefix + (rounds != 5000 ? "rounds=\(rounds)$" : "") + String(decoding: s, as: UTF8.self) + "$"
        switch variant {
        case .sha256:
            let order: [(Int, Int, Int)] = [(0, 10, 20), (21, 1, 11), (12, 22, 2), (3, 13, 23), (24, 4, 14),
                                            (15, 25, 5), (6, 16, 26), (27, 7, 17), (18, 28, 8), (9, 19, 29)]
            for (x, y, z) in order { out += b64(c[x], c[y], c[z], 4) }
            out += b64(0, c[31], c[30], 3)
        case .sha512:
            let order: [(Int, Int, Int)] = [(0, 21, 42), (22, 43, 1), (44, 2, 23), (3, 24, 45), (25, 46, 4),
                                            (47, 5, 26), (6, 27, 48), (28, 49, 7), (50, 8, 29), (9, 30, 51),
                                            (31, 52, 10), (53, 11, 32), (12, 33, 54), (34, 55, 13), (56, 14, 35),
                                            (15, 36, 57), (37, 58, 16), (59, 17, 38), (18, 39, 60), (40, 61, 19),
                                            (62, 20, 41)]
            for (x, y, z) in order { out += b64(c[x], c[y], c[z], 4) }
            out += b64(0, 0, c[63], 2)
        }
        return out
    }

    static func hexHash(_ text: String, method: String) -> String {
        let data = Data(text.utf8)
        let bytes: [UInt8]
        switch method.lowercased() {
        case "sha256": bytes = Array(SHA256.hash(data: data))
        case "sha512": bytes = Array(SHA512.hash(data: data))
        default: bytes = Array(Insecure.MD5.hash(data: data))
        }
        return bytes.map { String(format: "%02x", $0) }.joined()
    }
}
