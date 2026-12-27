import XCTest
@testable import MudiBar

@MainActor
final class MudiBarTests: XCTestCase {
    /// 5G NSA: two LTE carriers and two on n78, one of them without values.
    let nsa: [String: Any] = ["modem.get_cell_info": ["network_type": 51, "slot": 1, "signal": [
        ["band": 20, "ca": 0, "network_type": 4, "rsrp": -90, "sinr": 11, "strength": 3],
        ["band": 3, "ca": 1, "network_type": 4, "rsrp": -97, "sinr": 5],
        ["band": 78, "ca": 2, "network_type": 51, "rsrp": -101, "sinr": 17, "bandwidth": 80],
        ["band": 78, "ca": 3, "network_type": 51, "rsrp": -32768],
    ] as [[String: Any]]] as [String: Any]]

    func testCrypt() {
        // Expected values from `openssl passwd`.
        XCTAssertEqual(UnixCrypt.crypt(password: "hunter2", salt: "saltsalt", alg: 1), "$1$saltsalt$ZliGyAN3DciDHEkDboonh/")
        XCTAssertEqual(UnixCrypt.crypt(password: "hunter2", salt: "saltsalt", alg: 5), "$5$saltsalt$OIdfjX.u4Y3SJ4I2bX8w5BMf1VAUhHABNUirScDzZi3")
        XCTAssertEqual(UnixCrypt.crypt(password: "hunter2", salt: "saltsalt", alg: 6), "$6$saltsalt$8iYtNHxjWRl.NF6oNZ5tF.iKFlQREaXBLlSmZKP6dy9l5z3vsooWNW0/GZ6Nej73/TFug6pIPSqbJoCT6dfnj.")
    }

    func testMainConnectionIsShownByDefault() {
        let s = RouterStore.parse(nsa)
        XCTAssertEqual(s.shownBand, "B20")
        XCTAssertEqual(s.rsrp, -90)
        XCTAssertEqual(s.bars, 3)
        XCTAssertEqual(s.band, "B20+B3+n78")
    }

    func testChosenConnection() {
        let s = RouterStore.parse(nsa, band: "n78")
        XCTAssertEqual(s.rsrp, -101)
        XCTAssertEqual(s.sinr, 17)
        XCTAssertEqual(s.bars, 1)
        XCTAssertEqual(s.cells.map(\.band), ["B20", "B3", "n78", "n78 #2"])
        XCTAssertNil(s.cells[3].rsrp)
        XCTAssertEqual(RouterStore.parse(nsa, band: "n1").shownBand, "B20")
    }

    func testLogKeepsAllConnections() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        // A line from before all connections were logged.
        let old = "\(Int(Date().timeIntervalSince1970) - 60),1,5G NSA,B20+B3+n78,-90,11,135,707\n"
        try old.write(to: dir.appendingPathComponent("signal-log.csv"), atomically: true, encoding: .utf8)
        let cells = RouterStore.parse(nsa).cells
        SignalLog(dir: dir).append(LogPoint(t: Date(), slot: 1, rat: "5G NSA", band: "B20+B3+n78", rsrp: -90, sinr: 11,
                                            down: 1, up: 2, cells: LogPoint.join(cells)))
        let points = SignalLog(dir: dir).points
        XCTAssertEqual(points.count, 2)
        XCTAssertEqual(points[0].signal("B20").rsrp, -90)
        XCTAssertNil(points[0].signal("n78").rsrp)
        XCTAssertEqual(points[1].signal("n78").rsrp, -101)
        XCTAssertEqual(points[1].signal("n78").sinr, 17)
        XCTAssertEqual(points[1].signal(nil).rsrp, -90)
    }

    func testEmptyAnswersAreBridgedForAWhile() {
        let store = RouterStore(demo: true)
        let start = Date()
        store.accept("modem.get_cell_info", nsa["modem.get_cell_info"]!, now: start)
        XCTAssertFalse(store.accept("modem.get_cell_info", [String: Any](), now: start.addingTimeInterval(60)))
        XCTAssertEqual(RouterStore.parse(store.raw).cells.count, 4)
        XCTAssertTrue(store.accept("modem.get_cell_info", [String: Any](), now: start.addingTimeInterval(120)))
        XCTAssertEqual(RouterStore.parse(store.raw).cells.count, 0)
    }

    func testSections() {
        let store = RouterStore(demo: true)
        store.sectionChoices = [:]
        XCTAssertTrue(store.shows(.cellularCard) && store.shows(.networkCard) && store.shows(.systemCard))
        XCTAssertFalse(store.shows(.wifi) || store.shows(.cellularTab) || store.shows(.smsTab))
        XCTAssertFalse(store.needed("modem.get_band_config"))
        XCTAssertTrue(store.needed("modem.get_cell_info"))
        store.show(.cellularTab, true)
        XCTAssertTrue(store.needed("modem.get_band_config"))
        store.show(.bandLock, false)
        XCTAssertFalse(store.needed("modem.get_band_config"))
        XCTAssertTrue(store.needed("modem.get_traffic_config"))
    }

    func testRedaction() {
        let r = J.redact(["body": "code 482913", "iccid": "8901", "imei": "3569", "ok": 1] as [String: Any]) as? [String: Any]
        XCTAssertEqual(r?["body"] as? String, "<redacted>")
        XCTAssertEqual(r?["iccid"] as? String, "<redacted>")
        XCTAssertEqual(r?["imei"] as? String, "<redacted>")
        XCTAssertEqual(r?["ok"] as? Int, 1)
    }
}
