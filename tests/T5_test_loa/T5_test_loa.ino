// T5 (ban test LOA rieng) - 2 che do, chon bang CONTINUOUS ben duoi:
//   true  = phat LIEN TUC 30% (de do dien ap, lac tung day tim cho tiep xuc kem)
//   false = phat tieng sin TO DAN roi NHO DAN, lap lai mai.
// Khong dung mic (mic cam nguyen cung duoc). Ampli MAX98357A + loa noi nhu T4.
// Cach dung: nap -> mo Serial Monitor 115200 -> nghe loa, doi chieu voi dong dang in:
//   - khi TO DAN: tieng bat dau RE / be tu muc nao?
//   - khi NHO DAN: het re tu muc nao?
//   - muc 1-5% co sach khong? (re ca o muc nho -> loi day/ampli/loa, khong phai do am luong)
// Neu ESP32 tu khoi dong lai giua chung: lan sau se in "SUT AP o muc X%" va chi phat duoi muc do.
// Ban chan doan mic+loa cu da luu o tests/_backup/T5_chan_doan_mic_loa.ino.txt

#include <ESP_I2S.h>

const int SPK_BCLK = 18, SPK_LRC = 19, SPK_DIN = 21;  // MAX98357A, I2S1

const uint32_t SAMPLE_RATE = 16000;
float TONE_HZ = 440.0f;  // tan so; che do lien tuc: go "f1000" + Enter de doi khi dang phat
const int TONE_MS = 1500, FADE_MS = 20;  // khong co khoang im giua cac muc
const float LEVELS[] = {0.01f, 0.02f, 0.05f, 0.10f, 0.15f, 0.20f, 0.30f,
                        0.40f, 0.50f, 0.60f, 0.70f, 0.80f, 0.90f, 1.00f};
const int N = sizeof(LEVELS) / sizeof(LEVELS[0]);
const int CHUNK = 256;  // frame moi lan ghi I2S
const bool CONTINUOUS = true;   // true = phat lien tuc 1 muc; false = to dan roi nho dan
const int CONT_STEP = 6;       // LEVELS[6] = 30%

I2SClass spk;
int16_t buf[CHUNK * 2];  // stereo 16-bit
float phase = 0;
unsigned shortWrites = 0;
int maxStep = N - 1;
bool useFade = true;  // tat khi phat lien tuc de tieng khong bi hut moi 2 s
float curAmp = 0;     // bien do dang phat, de chuyen muc em (khong ngat tieng)

// Giu lai qua lan reset do sut ap (mat khi rut dien / nhan EN)
RTC_NOINIT_ATTR uint32_t rtcMagic;
RTC_NOINIT_ATTR int rtcStep;
const uint32_t MAGIC = 0x5EA4E5;

// Phat 'ms' mili giay tieng sin bien do 'amp' (0..1), noi tiep tieng truoc khong ngat.
// 20 ms dau truot em tu muc cu sang muc moi de khong nghe tieng "bup" (de nham la re).
void playTone(float amp, int ms) {
  const size_t total = (size_t)SAMPLE_RATE * ms / 1000;
  const size_t fade = useFade ? (size_t)SAMPLE_RATE * FADE_MS / 1000 : 0;
  const float inc = 2.0f * PI * TONE_HZ / SAMPLE_RATE;
  size_t n = 0;
  while (n < total) {
    int frames = (total - n) > CHUNK ? CHUNK : (total - n);
    for (int i = 0; i < frames; i++, n++) {
      float a = (n < fade) ? curAmp + (amp - curAmp) * n / fade : amp;
      int16_t s = (int16_t)(a * 32767.0f * sinf(phase));
      phase += inc;
      if (phase > 2.0f * PI) phase -= 2.0f * PI;
      buf[i * 2] = s;
      buf[i * 2 + 1] = s;
    }
    size_t bytes = frames * 2 * sizeof(int16_t);
    if (spk.write((uint8_t*)buf, bytes) < bytes) shortWrites++;
  }
  curAmp = amp;
}

void step(int i, const char* dir) {
  rtcMagic = MAGIC;
  rtcStep = i;
  shortWrites = 0;
  Serial.printf("  [%-5s %2d/%d] muc %3.0f%%  (%5.1f dBFS)\n", dir, i + 1, N,
                LEVELS[i] * 100, 20.0f * log10f(LEVELS[i]));
  playTone(LEVELS[i], TONE_MS);
  if (shortWrites) Serial.printf("    CANH BAO: ghi thieu %u lan -> I2S loa bi nghen\n", shortWrites);
}

void setup() {
  Serial.begin(115200);
  delay(1000);
  Serial.println();
  Serial.println("===== T5: TEST LOA RIENG - TO DAN ROI NHO DAN =====");
  esp_reset_reason_t r = esp_reset_reason();
  Serial.printf("Ly do khoi dong: %d (1 = cap nguon / nhan EN, 9 = sut ap)\n", (int)r);
  if (r == ESP_RST_BROWNOUT && rtcMagic == MAGIC && rtcStep >= 0 && rtcStep < N) {
    maxStep = rtcStep > 0 ? rtcStep - 1 : 0;
    Serial.printf("!!! LAN TRUOC BI SUT AP khi phat muc %.0f%% -> nguon khong du cho loa.\n",
                  LEVELS[rtcStep] * 100);
    Serial.printf("    Lan nay chi phat toi %.0f%%.\n", LEVELS[maxStep] * 100);
  }
  rtcMagic = 0;

  spk.setPort(I2S_NUM_1);
  spk.setPins(SPK_BCLK, SPK_LRC, SPK_DIN);
  if (!spk.begin(I2S_MODE_STD, SAMPLE_RATE, I2S_DATA_BIT_WIDTH_16BIT, I2S_SLOT_MODE_STEREO)) {
    Serial.println("LOI: khong khoi dong duoc I2S loa");
    while (true) delay(1000);
  }
  if (CONTINUOUS) {
    Serial.printf("CHE DO LIEN TUC: sin %.0f Hz muc %.0f%%, phat mai khong ngat.\n", TONE_HZ,
                  LEVELS[CONT_STEP < maxStep ? CONT_STEP : maxStep] * 100);
    Serial.println("Doi khi dang phat: go so % (vd 10) hoac f + tan so (vd f1000), roi Enter.");
    return;
  }
  Serial.printf("Tieng sin %.0f Hz LIEN TUC khong ngat, moi muc %d ms roi doi muc.\n", TONE_HZ, TONE_MS);
  Serial.println("Ghi lai: muc nao bat dau RE khi to dan, muc nao het RE khi nho dan, 1-5% co sach khong.");
}

void loop() {
  if (CONTINUOUS) {
    static float level = LEVELS[CONT_STEP < maxStep ? CONT_STEP : maxStep];
    static unsigned ticks = 0;
    static String cmd;
    while (Serial.available()) {  // lenh: "10" = 10%, "f1000" = 1000 Hz
      char c = Serial.read();
      if (c != '\n' && c != '\r') { cmd += c; continue; }
      cmd.trim();
      if (cmd.length()) {
        if (cmd[0] == 'f' || cmd[0] == 'F') {
          float hz = cmd.substring(1).toFloat();
          if (hz >= 50 && hz <= 7000) TONE_HZ = hz;
        } else {
          float pct = cmd.toFloat();
          if (pct >= 0 && pct <= 100) level = pct / 100.0f;
        }
        Serial.printf("  >> doi: %.0f Hz, muc %.0f%%\n", TONE_HZ, level * 100);
      }
      cmd = "";
    }
    int i = 0;  // muc gan nhat trong LEVELS (de bao sut ap)
    while (i + 1 < N && LEVELS[i + 1] <= level) i++;
    rtcMagic = MAGIC;
    rtcStep = i;
    shortWrites = 0;
    playTone(level, 250);  // doan ngan de doi lenh nhanh; truot em 20 ms khi doi muc
    if (++ticks % 8 == 0)
      Serial.printf("  dang phat %.0f Hz muc %.0f%% | %u s%s\n", TONE_HZ, level * 100, ticks / 4,
                    shortWrites ? " | CANH BAO: ghi thieu -> I2S loa bi nghen" : "");
    return;
  }
  static int cycle = 0;
  cycle++;
  Serial.printf("\n=== Vong %d: TO DAN ===\n", cycle);
  for (int i = 0; i <= maxStep; i++) step(i, "len");
  Serial.println("=== NHO DAN ===");
  for (int i = maxStep - 1; i >= 0; i--) step(i, "xuong");
}
