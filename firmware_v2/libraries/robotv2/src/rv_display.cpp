#include "rv_display.h"
#define LGFX_USE_V1
#include <LovyanGFX.hpp>
#include "font_vn_18.h"
#include "font_vn_34.h"
#include "rv_pins.h"

#if RV_LCD_ILI9341
using Panel = lgfx::Panel_ILI9341;
#else
using Panel = lgfx::Panel_ST7789;
#endif

class Lcd : public lgfx::LGFX_Device {
  Panel panel;
  lgfx::Bus_SPI bus;

 public:
  Lcd() {
    auto b = bus.config();
    b.spi_host = SPI2_HOST;
    b.freq_write = 20000000;
    b.spi_3wire = false;
    b.dma_channel = SPI_DMA_CH_AUTO;
    b.pin_sclk = PIN_LCD_SCK;
    b.pin_mosi = PIN_LCD_MOSI;
    b.pin_dc = PIN_LCD_DC;
    bus.config(b);
    panel.setBus(&bus);
    auto p = panel.config();
    p.pin_cs = PIN_LCD_CS;
    p.pin_rst = PIN_LCD_RST;
    p.panel_width = 240;
    p.panel_height = 320;
    p.readable = false;
    p.invert = RV_LCD_INVERT;
    p.rgb_order = RV_LCD_BGR;
    p.bus_shared = false;
    panel.config(p);
    setPanel(&panel);
  }
};

constexpr int W = 240, TOP_H = 32, STATE_Y = 36, STATE_H = 168, SUB_Y = 208, SUB_H = 64, BOT_Y = 280, BOT_H = 40;
constexpr int CX = W / 2, ICON_Y = 66, ICON_R = 48, TITLE_Y = 144, SUB_TEXT_Y = SUB_H / 2;
constexpr int BAR_X = 20, BAR_Y = 8, BAR_W = 200, BAR_H = 16, TOAST_Y = 8, TOAST_H = 48;
constexpr uint32_t BG = 0x000000, WHITE = 0xFFFFFF, DIM = 0x95A5A6, DARK = 0x2C3E50, GREEN = 0x2ECC71, RED = 0xE74C3C,
                   ORANGE = 0xF39C12, BLUE = 0x3498DB, GRAY = 0x7F8C8D, PURPLE = 0x9B59B6, YELLOW = 0xF1C40F;
constexpr uint32_t DOT_MS = 300, LEVEL_MS = 66;

struct Look {
  const char* title;
  uint32_t color;
};
static const Look LOOKS[] = {{"Khởi động", GRAY},    {"Vào WiFi…", GRAY},    {"Kết nối lại…", GRAY},
                             {"Sẵn sàng", GREEN},    {"Đang nghe", RED},     {"Đang dịch", ORANGE},
                             {"Đang nói", BLUE},     {"Cài WiFi", PURPLE}};

static Lcd lcd;
static LGFX_Sprite top(&lcd), mid(&lcd), sub(&lcd), bottom(&lcd);
static Screen screen = Screen::Boot;
static String subText;
static char linkText[16] = "--";
static StatusInfo status = {-127, linkText, false, -1, false};
static String toastText;
static uint32_t toastUntil = 0, levelElapsed = 0, lastDot = 0, lastLevel = 0;
static float levelDb = -90;
static uint8_t dotPhase = 0;
static bool dirtyTop = true, dirtyMid = true, dirtySub = true, dirtyBottom = true, bottomShowsLow = false, clearAll = false;

static bool makeSprite(LGFX_Sprite& s, int h, const uint8_t* font) {
  s.setPsram(true);
  s.setColorDepth(16);
  if (!s.createSprite(W, h)) return false;
  s.loadFont(font);
  s.setTextDatum(textdatum_t::middle_center);
  return true;
}

static void drawIcon() {
  uint32_t c = LOOKS[(int)screen].color;
  mid.fillCircle(CX, ICON_Y, ICON_R, c);
  switch (screen) {
    case Screen::Ready:
      mid.drawWideLine(CX - 22, ICON_Y + 2, CX - 6, ICON_Y + 18, 7, WHITE);
      mid.drawWideLine(CX - 6, ICON_Y + 18, CX + 24, ICON_Y - 14, 7, WHITE);
      break;
    case Screen::Listening:
      mid.fillRoundRect(CX - 10, ICON_Y - 30, 20, 34, 10, WHITE);
      mid.fillArc(CX, ICON_Y - 6, 18, 22, 0, 180, WHITE);
      mid.fillRect(CX - 2, ICON_Y + 16, 4, 10, WHITE);
      mid.fillRect(CX - 12, ICON_Y + 26, 24, 4, WHITE);
      break;
    case Screen::Translating:
      for (int i = 0; i < 3; i++) mid.fillCircle(CX - 24 + i * 24, ICON_Y, 7, WHITE);
      break;
    case Screen::Speaking:
      mid.fillRect(CX - 26, ICON_Y - 9, 12, 18, WHITE);
      mid.fillTriangle(CX - 16, ICON_Y, CX + 2, ICON_Y - 22, CX + 2, ICON_Y + 22, WHITE);
      for (int i = 0; i < 2; i++) {
        mid.fillArc(CX + 6, ICON_Y, 10 + i * 10, 14 + i * 10, 315, 359, WHITE);
        mid.fillArc(CX + 6, ICON_Y, 10 + i * 10, 14 + i * 10, 0, 45, WHITE);
      }
      break;
    case Screen::BleSetup:
      mid.drawWideLine(CX - 12, ICON_Y - 14, CX + 12, ICON_Y + 10, 4, WHITE);
      mid.drawWideLine(CX + 12, ICON_Y + 10, CX, ICON_Y + 22, 4, WHITE);
      mid.drawWideLine(CX, ICON_Y + 22, CX, ICON_Y - 22, 4, WHITE);
      mid.drawWideLine(CX, ICON_Y - 22, CX + 12, ICON_Y - 10, 4, WHITE);
      mid.drawWideLine(CX + 12, ICON_Y - 10, CX - 12, ICON_Y + 14, 4, WHITE);
      break;
    default:
      for (int i = 0; i < 3; i++) mid.fillArc(CX, ICON_Y + 16, 10 + i * 10, 15 + i * 10, 225, 315, WHITE);
      mid.fillCircle(CX, ICON_Y + 16, 4, WHITE);
      break;
  }
}

static void drawMid() {
  mid.fillScreen(BG);
  drawIcon();
  mid.setTextColor(LOOKS[(int)screen].color, BG);
  mid.drawString(LOOKS[(int)screen].title, CX, TITLE_Y);
  mid.pushSprite(0, STATE_Y);
}

static void drawSub() {
  sub.fillScreen(BG);
  if (millis() < toastUntil) {
    sub.fillRoundRect(4, TOAST_Y, W - 8, TOAST_H, 10, DARK);
    sub.setTextColor(WHITE, DARK);
    sub.drawString(toastText, CX, SUB_TEXT_Y);
  } else if (screen == Screen::Listening) {
    int bar = (int)(BAR_W * constrain((levelDb + 60.0f) / 60.0f, 0.0f, 1.0f));
    uint32_t c = levelDb > -10 ? RED : levelDb > -25 ? YELLOW : GREEN;
    sub.fillRoundRect(BAR_X, BAR_Y, BAR_W, BAR_H, BAR_H / 2, DARK);
    if (bar >= BAR_H) sub.fillRoundRect(BAR_X, BAR_Y, bar, BAR_H, BAR_H / 2, c);
    sub.setTextColor(DIM, BG);
    sub.drawString(String(levelElapsed / 1000) + " s", CX, BAR_Y + BAR_H + 22);
  } else if (screen == Screen::Translating) {
    for (int i = 0; i < 3; i++) sub.fillCircle(CX - 20 + i * 20, SUB_TEXT_Y, i == dotPhase ? 6 : 4, i == dotPhase ? ORANGE : DARK);
  } else {
    sub.setTextColor(DIM, BG);
    sub.drawString(subText, CX, SUB_TEXT_Y);
  }
  sub.pushSprite(0, SUB_Y);
}

static void drawTop() {
  top.fillScreen(BG);
  int bars = status.rssi >= -55 ? 4 : status.rssi >= -65 ? 3 : status.rssi >= -75 ? 2 : status.rssi >= -85 ? 1 : 0;
  for (int i = 0; i < 4; i++) top.fillRect(8 + i * 6, 24 - (6 + i * 4), 4, 6 + i * 4, i < bars ? WHITE : DARK);
  top.setTextDatum(textdatum_t::middle_left);
  top.setTextColor(WHITE, BG);
  top.drawString(status.link, 36, TOP_H / 2);
  if (status.battery >= 0) {
    uint32_t c = status.battery > 50 ? GREEN : status.battery >= 20 ? ORANGE : RED;
    top.drawRect(204, 9, 28, 14, WHITE);
    top.fillRect(232, 13, 3, 6, WHITE);
    top.fillRect(206, 11, 24 * status.battery / 100, 10, c);
    top.setTextDatum(textdatum_t::middle_right);
    top.setTextColor(c, BG);
    top.drawString(String(status.battery) + "%", 198, TOP_H / 2);
  }
  top.setTextDatum(textdatum_t::middle_center);
  top.pushSprite(0, 0);
}

static void drawBottom() {
  bottom.fillScreen(BG);
  if (bottomShowsLow) {
    bottom.setTextColor(RED, BG);
    bottom.drawString("Pin yếu – cần sạc", CX, BOT_H / 2);
  } else {
    bottom.setTextColor(DIM, BG);
    bottom.drawString(status.wireless ? "Mic cài áo" : "Mic máy", CX, BOT_H / 2);
  }
  bottom.pushSprite(0, BOT_Y);
}

void displayBegin() {
  lcd.init();
  lcd.setRotation(0);
  lcd.fillScreen(BG);
  bool ok = makeSprite(top, TOP_H, FONT_VN_18) & makeSprite(mid, STATE_H, FONT_VN_34) & makeSprite(sub, SUB_H, FONT_VN_18) &
            makeSprite(bottom, BOT_H, FONT_VN_18);
  if (!ok) Serial.println("[LCD] LOI: khong du PSRAM cho sprite");
  displayLoop();
}

void displaySetScreen(Screen s, const char* text) {
  if (!text) text = "";
  if (s == screen && subText == text) return;
  dirtyMid |= s != screen;
  screen = s;
  subText = text;
  dirtySub = true;
}

void displaySetStatus(const StatusInfo& s) {
  bool changed = s.rssi != status.rssi || strcmp(s.link, linkText) || s.battery != status.battery;
  bool bottomChanged = s.wireless != status.wireless || s.lowBattery != status.lowBattery;
  strlcpy(linkText, s.link, sizeof(linkText));
  status = s;
  status.link = linkText;
  dirtyTop |= changed;
  dirtyBottom |= bottomChanged;
}

void displaySetLevel(float db, uint32_t elapsedMs) {
  levelDb = db;
  levelElapsed = elapsedMs;
}

void displayToast(const char* text, uint32_t ms) {
  toastText = text;
  toastUntil = millis() + ms;
  dirtySub = true;
}

void displayLoop() {
  uint32_t now = millis();
  if (screen == Screen::Translating && now - lastDot >= DOT_MS) {
    lastDot = now;
    dotPhase = (dotPhase + 1) % 3;
    dirtySub = true;
  }
  if (screen == Screen::Listening && now - lastLevel >= LEVEL_MS) {
    lastLevel = now;
    dirtySub = true;
  }
  if (toastUntil && now >= toastUntil) {
    toastUntil = 0;
    dirtySub = true;
  }
  bool wantLow = status.lowBattery && (now / 2000) % 2;
  if (wantLow != bottomShowsLow) {
    bottomShowsLow = wantLow;
    dirtyBottom = true;
  }
  if (clearAll) {
    lcd.fillScreen(BG);
    clearAll = false;
  }
  if (dirtyTop) drawTop();
  if (dirtyMid) drawMid();
  if (dirtySub) drawSub();
  if (dirtyBottom) drawBottom();
  dirtyTop = dirtyMid = dirtySub = dirtyBottom = false;
}

void displayTestPattern(const char* label) {
  const uint32_t bars[] = {RED, GREEN, BLUE, WHITE, YELLOW};
  for (int i = 0; i < 5; i++) lcd.fillRect(0, i * 24, W, 24, bars[i]);
  mid.fillScreen(BG);
  mid.setTextColor(WHITE, BG);
  mid.drawString("Sẵn sàng", CX, 30);
  mid.drawString("Đang dịch", CX, 80);
  mid.pushSprite(0, 120);
  sub.fillScreen(BG);
  sub.setTextColor(YELLOW, BG);
  sub.drawString(label, CX, 16);
  sub.drawString("Đỏ Lá Lam Trắng Vàng", CX, 44);
  sub.pushSprite(0, 256);
  clearAll = dirtyTop = dirtyMid = dirtySub = dirtyBottom = true;
}
