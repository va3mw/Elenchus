#!/usr/bin/env python3
"""Stand-in radio for testing Elenchus without hardware. Listens on 127.0.0.1:14992."""
import socket, struct, time

def meter_packet(values):
    payload = b"".join(struct.pack(">Hh", i, v) for i, v in values)
    words = 7 + len(payload) // 4
    header = (3 << 28) | (1 << 27) | (1 << 22) | (1 << 20) | words
    return struct.pack(">IIIIIII", header, 0x700, 0x001C2D, 0x534C8002, 0, 0, 0) + payload

server = socket.socket()
server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
server.bind(("127.0.0.1", 14992))
server.listen(1)
conn, _ = server.accept()
udp = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
send = lambda s: conn.sendall((s + "\n").encode())
send("V1.4.0.0")
send("H12345678")

port, buf = None, b""
while b"meter list" not in buf:
    buf += conn.recv(4096)
for line in buf.decode().splitlines():
    if "udpport" in line:
        port = int(line.split()[-1])

send('R3|0|model="FLEX-6600",chassis_serial="1234-5678-9012-3456",name="Shack",callsign="N0CALL",ip="10.1.2.3"')
send("R4|0|SmartSDR-MB=3.9.1.1#PSoC-MBTRX=2.0.0.0")
defs = [(1, "RAD", "+13.8A", "Volts"), (2, "TX-", "PATEMP", "degC"),
        (3, "RAD", "MAINFAN", "RPM"), (4, "TX-", "SWR", "SWR"), (5, "RAD", "PASTAT", "bits"),
        (6, "TX-", "FWDPWR", "dBm"), (7, "RAD", "FPGATEMP", "degC"),
        (8, "TX-", "REFPWR", "dBm")]
send("R99|0|meter " + "".join(f"{i}.src={s}#{i}.num=0#{i}.nam={n}#{i}.unit={u}#" for i, s, n, u in defs))

try:
    for tick in range(40):
        swr = 3.2 if 10 <= tick < 20 else 1.2
        udp.sendto(meter_packet([(1, int(13.6 * 256)), (2, 42 * 64), (3, 1450), (4, int(swr * 128)), (5, 6 if 19 <= tick < 25 else 0), (6, 44 * 128 if 5 <= tick < 20 else 0), (7, 55 * 64), (8, 20 * 128 if 5 <= tick < 20 else 0)]), ("127.0.0.1", port))
        if tick == 5:
            send("S0|interlock state=TRANSMITTING reason= source=SW tx_allowed=1")
        if tick == 2:
            send("S0|transmit freq=14.200000 tx_antenna=ANT1")
            send("S0|slice 0 in_use=1 client_handle=0x1 txant=ANT1 tx=0")
            send("S0|slice 1 in_use=1 client_handle=0x2 txant=ANT2 tx=1")
            send("S0|slice 1 txant=XVTA")
            send("S0|atu status=TUNE_MANUAL_BYPASS atu_enabled=1 memories_enabled=0 using_mem=0")
            send("S0|atu status=TUNE_MANUAL_BYPASS memories_enabled=0 using_mem=0")
        if tick == 8:
            send("S0|atu status=TUNE_IN_PROGRESS memories_enabled=0 using_mem=0")
        if tick == 15:
            send("S0|atu status=TUNE_FAIL_BYPASS memories_enabled=0 using_mem=0")
        if tick == 20:
            send("S0|interlock state=TX_FAULT reason=SOMETHING_NEW tx_allowed=0")
            send("S0|interlock state=NOT_READY reason=PA_FAULT tx_allowed=0")
            send("MF3000003|Reverse power error")
            send("M31FFFFFF|A code nobody listed")
            send("M31FFFFFE|Client 10.1.2.3 serial 1234-5678-9012-3456 station=Shack dropped")
        time.sleep(0.1)
    time.sleep(3)
except OSError:
    pass
