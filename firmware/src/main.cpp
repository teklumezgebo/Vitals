// Normal firmware: reads the MAX30102, computes HR and SpO2, sends VITALS frames (docs/protocol.md).
// Nothing but protocol bytes goes out on Serial (P-03). For the wiring check, build the diag env.
#include <Arduino.h>
#include <Wire.h>
#include "MAX30105.h"
#include "spo2_algorithm.h"

const uint32_t FINGER_IR = 50000;  // shortcut: fixed finger threshold from the diag build, tune once real readings are logged
const int N = 100;                 // SparkFun algorithm needs 4 s at 25 samples/s
const int STEP = 25;               // new samples per update: 1 s -> VITALS at 1 Hz
const uint8_t SENSOR_OFF = 0x01, HR_INVALID = 0x02, SPO2_INVALID = 0x04;

MAX30105 sensor;
bool sensorOk = false;
uint32_t red[N], ir[N];
int fingerRun = 0;  // consecutive samples with a finger; values are valid only once the whole buffer has one
uint8_t seq = 0;

// CRC-16/CCITT-FALSE, same as VitalSigns.Core Crc16 (protocol section 3)
uint16_t crc16(const uint8_t *d, size_t n) {
  uint16_t crc = 0xFFFF;
  while (n--) {
    crc ^= (uint16_t)(*d++) << 8;
    for (int i = 0; i < 8; i++) crc = (crc & 0x8000) ? (crc << 1) ^ 0x1021 : crc << 1;
  }
  return crc;
}

void sendVitals(uint8_t hr, uint8_t spo2, uint8_t flags) {
  uint8_t f[9] = {0xAA, seq++, 0x01, 3, hr, spo2, flags};
  uint16_t c = crc16(f + 1, 6);
  f[7] = c & 0xFF;  // little-endian (P-01)
  f[8] = c >> 8;
  Serial.write(f, sizeof f);
}

void sendSensorOff() { sendVitals(0, 0, SENSOR_OFF | HR_INVALID | SPO2_INVALID); }  // P-40

// One sample, or false if none arrives within 1 s (sensor unplugged).
bool readSample(uint32_t &r, uint32_t &i) {
  uint32_t start = millis();
  while (!sensor.available()) {
    sensor.check();
    if (millis() - start > 1000) return false;
  }
  r = sensor.getFIFORed();
  i = sensor.getFIFOIR();
  sensor.nextSample();
  return true;
}

void setup() {
  Serial.begin(115200);
}

void loop() {
  if (!sensorOk) {
    sensorOk = sensor.begin(Wire, I2C_SPEED_FAST);  // ESP32 default pins: SDA 21, SCL 22
    if (!sensorOk) { sendSensorOff(); delay(1000); return; }
    // LED 0x24 (~7 mA) as in diag, so FINGER_IR still applies; 100 Hz averaged by 4 = 25 samples/s
    sensor.setup(0x24, 4, 2, 100, 411, 4096);
    fingerRun = 0;
  }

  memmove(red, red + STEP, (N - STEP) * sizeof red[0]);
  memmove(ir, ir + STEP, (N - STEP) * sizeof ir[0]);
  for (int k = N - STEP; k < N; k++) {
    if (!readSample(red[k], ir[k])) { sensorOk = false; sendSensorOff(); return; }
    fingerRun = ir[k] > FINGER_IR ? fingerRun + 1 : 0;
  }

  if (fingerRun == 0) { sendSensorOff(); return; }

  int32_t spo2 = 0, hr = 0;
  int8_t spo2Ok = 0, hrOk = 0;
  if (fingerRun >= N) maxim_heart_rate_and_oxygen_saturation(ir, N, red, &spo2, &spo2Ok, &hr, &hrOk);
  uint8_t flags = 0;
  if (!hrOk || hr <= 0 || hr > 255) { flags |= HR_INVALID; hr = 0; }
  if (!spo2Ok || spo2 < 0 || spo2 > 100) { flags |= SPO2_INVALID; spo2 = 0; }
  sendVitals(hr, spo2, flags);
}
