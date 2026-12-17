# Serial Protocol

**Protocol version:** 1 (draft, under review)
**Link:** USB serial, 115200 baud, 8 data bits, no parity, 1 stop bit (8N1)
**Parties:** *device* (ESP32 firmware) and *app* (PC, `VitalSigns.Core` parser)

The words **must**, **must not** and **should** are used as in RFC 2119:
*must* = required, *should* = recommended unless there is a good reason.

---

## 1. General rules

| ID | Rule |
|---|---|
| P-01 | All multi-byte values are **little-endian** (low byte first), including the CRC. |
| P-02 | Reserved bits and bytes **must** be sent as 0 and **must** be ignored on receive. |
| P-03 | In normal operation the device **must not** print text (debug logs, `Serial.println`) on the serial port. Every byte on the wire is protocol. |
| P-04 | Either side **must** tolerate garbage bytes on the line (e.g. boot messages from the ESP32 bootloader) by resynchronising (section 4). |

---

## 2. Frame format

```
+------+-----+------+-----+-----------------+-------+-------+
| SYNC | SEQ | TYPE | LEN | PAYLOAD         | CRC_L | CRC_H |
| 0xAA | u8  | u8   | u8  | LEN bytes       | u8    | u8    |
+------+-----+------+-----+-----------------+-------+-------+
  1      1     1      1     0..MAX_PAYLOAD    2
```

| Field | Size | Meaning |
|---|---|---|
| SYNC | 1 | Always `0xAA`. Marks a possible frame start. |
| SEQ | 1 | Sequence number, 0–255, +1 per frame sent, wraps 255 → 0. |
| TYPE | 1 | Message type (section 5). |
| LEN | 1 | Number of payload bytes. |
| PAYLOAD | LEN | Message body. Layout depends on TYPE. |
| CRC | 2 | CRC16 over SEQ, TYPE, LEN and PAYLOAD (not SYNC). Low byte first. |

| ID | Rule |
|---|---|
| P-10 | `MAX_PAYLOAD` = **32** bytes. A frame with LEN > 32 is invalid. |
| P-11 | Frame size = 6 + LEN bytes. Largest frame = 38 bytes. |

> **Why a small MAX_PAYLOAD:** if noise corrupts LEN to e.g. 250, a parser without a limit
> waits for 250 bytes and loses several good frames. With a limit it rejects the frame at once.

---

## 3. CRC16

| Parameter | Value |
|---|---|
| Algorithm | CRC-16/CCITT-FALSE |
| Polynomial | `0x1021` |
| Initial value | `0xFFFF` |
| Input / output reflected | No / No |
| Final XOR | `0x0000` |
| **Check value** | `"123456789"` (ASCII) → **`0x29B1`** |

| ID | Rule |
|---|---|
| P-20 | Both device and app implementations **must** pass the check value in a unit test. |

Reference (bitwise, no table):

```
crc = 0xFFFF
for each byte b:
    crc = crc XOR (b << 8)
    repeat 8 times:
        if crc & 0x8000: crc = ((crc << 1) XOR 0x1021) & 0xFFFF
        else:            crc = (crc << 1) & 0xFFFF
```

---

## 4. Receiving and resynchronisation

The receiver processes bytes as a stream. Bytes may arrive in any chunk size: a frame may be
split across reads, and one read may hold several frames.

| ID | Rule |
|---|---|
| P-30 | Skip bytes until `0xAA` is found. Each skipped byte is counted as *discarded*. |
| P-31 | After SYNC, read SEQ, TYPE, LEN. If LEN > MAX_PAYLOAD, the frame is a *length error*. |
| P-32 | Wait until the whole frame has arrived (6 + LEN bytes), then check the CRC. |
| P-33 | On a CRC error or length error, drop **only the SYNC byte** and search again from the next byte (P-30). Do not skip the whole frame: the real frame start may be inside it. |
| P-34 | A frame with a valid CRC but an **unknown TYPE** is ignored and counted. It does not count as an error (allows newer firmware). |
| P-35 | A frame with a valid CRC, known TYPE, but **wrong LEN for that type** is a *length error* and is discarded. |
| P-36 | The receiver **must not** act on any frame that fails P-31 to P-35. |

### Counters

The app parser keeps these counters (shown in a diagnostics view, useful in tests):

| Counter | Increases when |
|---|---|
| `FramesOk` | a valid frame of known type is delivered |
| `CrcErrors` | CRC check fails |
| `LengthErrors` | LEN > MAX_PAYLOAD, or LEN wrong for the type |
| `UnknownTypes` | valid CRC, unknown TYPE |
| `BytesDiscarded` | a byte is skipped while searching for SYNC |
| `DroppedFrames` | sequence gap detected (section 6) |

---

## 5. Message types

| TYPE | Name | Direction | LEN | Rate |
|---|---|---|---|---|
| `0x01` | VITALS | device → app | 3 | 1 Hz |
| `0x02` | PLETH | device → app | 10 | 10 Hz (5 samples each = 50 samples/s) |
| `0x03` | STATUS | device → app | 6 | 1 Hz, on boot, and right after any change |
| `0x04` | COMMAND | app → device | 2 | on demand |

### 5.1 VITALS (`0x01`), LEN 3

| Offset | Field | Type | Meaning |
|---|---|---|---|
| 0 | `hr` | u8 | Heart rate, bpm (0–255) |
| 1 | `spo2` | u8 | SpO2, % (0–100) |
| 2 | `flags` | u8 | bit 0 `SENSOR_OFF`: no finger detected<br>bit 1 `HR_INVALID`: `hr` must not be used<br>bit 2 `SPO2_INVALID`: `spo2` must not be used<br>bits 3–7 reserved |

| ID | Rule |
|---|---|
| P-40 | When `SENSOR_OFF` is set, the device **must** also set `HR_INVALID` and `SPO2_INVALID`. |
| P-41 | The app **must not** display, alarm on, or log a value whose INVALID flag is set. |
| P-42 | `spo2` > 100 is treated as invalid by the app, even if the flag is clear. |

> Validity is carried in flags, not in "magic" values like `hr = 0`, so a real reading can never
> be mistaken for "no reading".

### 5.2 PLETH (`0x02`), LEN 10

| Offset | Field | Type | Meaning |
|---|---|---|---|
| 0–9 | `samples[5]` | 5 × u16 | Pleth waveform samples, oldest first, 20 ms apart (50 Hz). |

| ID | Rule |
|---|---|
| P-50 | Samples are unitless display values (0–65535). The app autoscales the waveform; it **must not** derive clinical values from them. |
| P-51 | In real-sensor mode the device scales/filters the raw IR signal into this range. |

### 5.3 STATUS (`0x03`), LEN 6

| Offset | Field | Type | Meaning |
|---|---|---|---|
| 0 | `protocol_version` | u8 | This document's version (1) |
| 1 | `mode` | u8 | `0` = SIMULATOR, `1` = REAL_SENSOR |
| 2 | `scenario` | u8 | Active scenario (table below). `0` in REAL_SENSOR mode. |
| 3 | `fw_major` | u8 | Firmware version |
| 4 | `fw_minor` | u8 | |
| 5 | `fw_patch` | u8 | |

Scenarios:

| Value | Scenario |
|---|---|
| 0 | NORMAL |
| 1 | DESATURATION |
| 2 | BRADYCARDIA |
| 3 | TACHYCARDIA |
| 4 | SENSOR_OFF |

| ID | Rule |
|---|---|
| P-60 | If `protocol_version` ≠ the app's version, the app **must** stop using data from the device and show a technical message ("Incompatible device firmware"). |
| P-61 | Until the first STATUS frame arrives, the app **must** treat the mode as unknown and **must not** log (REQ-DAT-001 needs a known SIMULATOR mode). |
| P-62 | When `mode` = REAL_SENSOR, the app shows "BENCH TEST — NOT RECORDED" and does not log (REQ-DAT-001). |

### 5.4 COMMAND (`0x04`), LEN 2

| Offset | Field | Type | Meaning |
|---|---|---|---|
| 0 | `command` | u8 | Command ID (table below) |
| 1 | `arg` | u8 | Argument (0 if unused) |

| Command | ID | `arg` | Device response |
|---|---|---|---|
| SET_SCENARIO | `0x01` | scenario value | Switch scenario, then send STATUS |
| REQUEST_STATUS | `0x02` | 0 | Send STATUS |

| ID | Rule |
|---|---|
| P-70 | The STATUS frame is the acknowledgement. The app considers a command applied only when a STATUS frame shows the new state. |
| P-71 | If no matching STATUS arrives within 1 s, the app **may** resend the command once, then shows an error. |
| P-72 | The device ignores unknown commands, invalid arguments, and SET_SCENARIO while in REAL_SENSOR mode. It still replies with STATUS, so the app sees the command did not take effect. |

---

## 6. Sequence numbers and timing

| ID | Rule |
|---|---|
| P-80 | Each sender has its own SEQ counter, starting at 0 on power-up. The device and app counters are independent. |
| P-81 | The receiver computes gaps as `(seq − last_seq − 1) mod 256` and adds the result to `DroppedFrames`. |
| P-82 | The first valid frame after connecting or reconnecting sets `last_seq` and never counts as a gap. |
| P-83 | The device sends no timestamps. The app timestamps each frame **on arrival**, in UTC. |
| P-84 | If the app receives no valid frame for **3 s**, it raises the "Connection lost" technical alarm. STATUS at 1 Hz serves as the heartbeat. |

> **Known limit:** a gap of exactly 256 frames (or a multiple) looks like no gap. At 12 frames/s
> that is about 21 s of silence, which P-84 already reports as "Connection lost" after 3 s. A device reboot
> also resets SEQ; the app sees a STATUS frame on boot and can treat it as a new session.

### Bandwidth

| Frame | Bytes | Per second | Bytes/s |
|---|---|---|---|
| VITALS | 9 | 1 | 9 |
| PLETH | 16 | 10 | 160 |
| STATUS | 12 | 1 | 12 |
| **Total** | | | **~181** |

115200 baud carries about 11 520 bytes/s, so the protocol uses under 2 % of the link.

---

## 7. Worked example

VITALS, SEQ 7, HR 72 bpm, SpO2 98 %, no flags:

```
AA  07  01  03  48  62  00  98  2E
│   │   │   │   └─payload─┘ └─CRC─┘
│   │   │   │   72  98  0   0x2E98, low byte first
│   │   │   └ LEN 3
│   │   └ TYPE VITALS
│   └ SEQ 7
└ SYNC
```

CRC input: `07 01 03 48 62 00` → `0x2E98` → sent as `98 2E`.
This frame **should** be one of the parser's unit tests.

---

## 8. Changing this protocol

| ID | Rule |
|---|---|
| P-90 | Any change to a frame layout, CRC, or rule above increases `protocol_version`. |
| P-91 | New message TYPEs may be added without a version change, because old apps ignore unknown types (P-34). |
| P-92 | Device and app changes for a new version are merged together, with updated tests on both sides. |
