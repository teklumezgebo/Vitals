// Wiring check: prints MAX30102 status as text. Build with: pio run -e diag -t upload
#include <Arduino.h>
#include <Wire.h>

const uint8_t MAX_ADDR = 0x57;
const uint8_t MAX_PART_ID = 0x15;

bool maxWrite(uint8_t reg, uint8_t val) {
  Wire.beginTransmission(MAX_ADDR);
  Wire.write(reg);
  Wire.write(val);
  return Wire.endTransmission() == 0;
}

bool maxRead(uint8_t reg, uint8_t *buf, uint8_t n) {
  Wire.beginTransmission(MAX_ADDR);
  Wire.write(reg);
  if (Wire.endTransmission(false) != 0) return false;
  return Wire.requestFrom(MAX_ADDR, n) == n && Wire.readBytes(buf, n) == n;
}

bool maxSetup() {
  maxWrite(0x09, 0x40);  // reset
  delay(10);
  return maxWrite(0x08, 0x10)     // FIFO rollover on
      && maxWrite(0x0A, 0x27)     // 100 samples/s, 18-bit
      && maxWrite(0x0C, 0x24)     // red LED ~7 mA
      && maxWrite(0x0D, 0x24)     // IR LED ~7 mA
      && maxWrite(0x09, 0x03);    // SpO2 mode: red + IR
}

// Newest sample: point the read pointer just behind the write pointer.
bool maxLatest(uint32_t &red, uint32_t &ir) {
  uint8_t wr, b[6];
  if (!maxRead(0x04, &wr, 1) || !maxWrite(0x06, (wr + 31) & 31) || !maxRead(0x07, b, 6)) return false;
  red = ((uint32_t)b[0] << 16 | b[1] << 8 | b[2]) & 0x3FFFF;
  ir  = ((uint32_t)b[3] << 16 | b[4] << 8 | b[5]) & 0x3FFFF;
  return true;
}

void setup() {
  Serial.begin(115200);
  pinMode(2, OUTPUT);
  Wire.begin(21, 22);  // SDA, SCL
  delay(200);
  Serial.printf("\n=== O2Sat boot: %s rev %d | flash %u MB ===\n",
                ESP.getChipModel(), ESP.getChipRevision(), ESP.getFlashChipSize() / 1048576);
}

void loop() {
  static bool on = false, ready = false;
  uint8_t id = 0;
  bool found = maxRead(0xFF, &id, 1) && id == MAX_PART_ID;

  if (!found) {
    if (ready) Serial.println("!! MAX30102 lost");
    ready = false;
  } else if (!ready) {
    ready = maxSetup();
    Serial.println(ready ? ">> MAX30102 found and configured" : "!! MAX30102 found but setup failed");
  }

  Serial.printf("up %lu s | ", millis() / 1000);
  uint32_t red, ir;
  if (!found) {
    Serial.println(id ? "MAX30102: wrong part id (check wiring)" : "MAX30102: NOT FOUND - check VIN->3V3, GND, SDA->D21, SCL->D22");
  } else if (ready && maxLatest(red, ir)) {
    // shortcut: fixed finger threshold, tune once real readings are logged
    Serial.printf("MAX30102 OK | IR %6lu red %6lu | finger %s\n", ir, red, ir > 50000 ? "YES" : "no");
  } else {
    Serial.println("MAX30102: read failed");
  }

  // LED: slow blink = all good, steady on = sensor missing
  on = found ? !on : true;
  digitalWrite(2, on);
  delay(500);
}
