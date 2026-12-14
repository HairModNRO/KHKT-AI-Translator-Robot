#include "rv_selftest.h"
#include <stdio.h>
#include <string>
#include <vector>
#include "rv_battery.h"
#include "rv_touch.h"

using E = TouchEvent;

struct Hit {
  E event;
  uint32_t ms;
  bool operator==(const Hit& o) const { return event == o.event && ms == o.ms; }
};

struct TouchCase {
  const char* name;
  std::vector<uint32_t> edges;
  uint32_t end;
  std::vector<Hit> expect;
};

static std::vector<Hit> simulate(const std::vector<uint32_t>& edges, uint32_t end) {
  TouchLogic logic;
  std::vector<Hit> got;
  bool level = false;
  size_t k = 0;
  for (uint32_t now = 1; now <= end; now++) {
    while (k < edges.size() && edges[k] <= now) {
      level = !level;
      k++;
    }
    E e = logic.update(now, level);
    if (e != E::None) got.push_back({e, now});
  }
  return got;
}

bool touchSelfTest(SelfTestLog log) {
  const E D = E::Down, C = E::Cancel, TS = E::TalkStart, TE = E::TalkEnd;
  const uint32_t B = TouchLogic::DEBOUNCE_MS, H = TouchLogic::HOLD_MS, G = TouchLogic::GAP_MS, M = TouchLogic::MAX_TALK_MS;
  const uint32_t L = H + 700, NEAR = 200 + G - 50, FAR = 200 + G + 50, GLITCH = 300 + H;
  const TouchCase cases[] = {
    {"giu lau", {100, 100 + L}, L + 1100, {{D, 100 + B}, {TS, 100 + B + H}, {TE, 100 + L + B}}},
    {"giu qua nguong 50 ms la noi", {100, 150 + H}, H + 1150, {{D, 100 + B}, {TS, 100 + B + H}, {TE, 150 + H + B}}},
    {"cham duoi nguong 10 ms la cham", {100, 90 + H}, H + G + 600, {{D, 100 + B}, {C, 90 + H + B}, {E::Hint, 90 + H + B + G}}},
    {"cham 0,5 giay (nhip tay that)", {100, 600}, G + 1200, {{D, 100 + B}, {C, 600 + B}, {E::Hint, 600 + B + G}}},
    {"2 lan cach duoi nguong", {100, 200, NEAR, NEAR + 100}, NEAR + G + 600,
     {{D, 100 + B}, {C, 200 + B}, {D, NEAR + B}, {C, NEAR + 100 + B}, {E::SwitchMic, NEAR + 100 + B + G}}},
    {"2 lan cach qua nguong", {100, 200, FAR, FAR + 100}, FAR + G + 600,
     {{D, 100 + B}, {C, 200 + B}, {E::Hint, 200 + B + G}, {D, FAR + B}, {C, FAR + 100 + B}, {E::Hint, FAR + 100 + B + G}}},
    {"cham 3 lan", {100, 200, 300, 400, 500, 600}, G + 1200,
     {{D, 100 + B}, {C, 200 + B}, {D, 300 + B}, {C, 400 + B}, {D, 500 + B}, {C, 600 + B}}},
    {"cham 4 lan", {100, 200, 300, 400, 500, 600, 700, 800}, G + 1400,
     {{D, 100 + B}, {C, 200 + B}, {D, 300 + B}, {C, 400 + B}, {D, 500 + B}, {C, 600 + B}, {D, 700 + B}, {C, 800 + B}}},
    {"cham 5 lan", {100, 180, 260, 340, 420, 500, 580, 660, 740, 820}, G + 1400,
     {{D, 100 + B}, {C, 180 + B}, {D, 260 + B}, {C, 340 + B}, {D, 420 + B}, {C, 500 + B}, {D, 580 + B}, {C, 660 + B},
      {D, 740 + B}, {C, 820 + B}, {E::WifiSetup, 820 + B + G}}},
    {"cham 6 lan", {100, 150, 200, 250, 300, 350, 400, 450, 500, 550, 600, 650}, G + 1200,
     {{D, 100 + B}, {C, 150 + B}, {D, 200 + B}, {C, 250 + B}, {D, 300 + B}, {C, 350 + B}, {D, 400 + B}, {C, 450 + B},
      {D, 500 + B}, {C, 550 + B}, {D, 600 + B}, {C, 650 + B}, {E::WifiSetup, 650 + B + G}}},
    {"nhieu 10 ms", {100, 110}, 600, {}},
    {"rung khi nhan", {100, 105, 110, 115, 120, 120 + L}, L + 1200, {{D, 120 + B}, {TS, 120 + B + H}, {TE, 120 + L + B}}},
    {"nhieu 10 ms khi giu", {100, GLITCH, GLITCH + 10, 100 + L}, L + 1100, {{D, 100 + B}, {TS, 100 + B + H}, {TE, 100 + L + B}}},
    {"tha truoc 30 giay", {100, M}, M + 1000, {{D, 100 + B}, {TS, 100 + B + H}, {TE, M + B}}},
    {"giu qua 30 giay", {100, M + 1000}, M + 2000, {{D, 100 + B}, {TS, 100 + B + H}, {TE, 100 + B + M}}},
    {"cham roi giu", {100, 200, 350, 350 + L}, L + 1400, {{D, 100 + B}, {C, 200 + B}, {D, 350 + B}, {TS, 350 + B + H}, {TE, 350 + L + B}}},
  };
  bool all = true;
  for (const TouchCase& c : cases) {
    std::vector<Hit> got = simulate(c.edges, c.end);
    bool ok = got == c.expect;
    all &= ok;
    std::string line = std::string(c.name) + (ok ? " DAT" : " LOI, nhan:");
    char hit[32];
    if (!ok)
      for (const Hit& h : got) {
        snprintf(hit, sizeof(hit), " %s@%u", touchEventName(h.event), (unsigned)h.ms);
        line += hit;
      }
    log(line.c_str());
  }
  return all;
}

bool batterySelfTest(SelfTestLog log) {
  const struct {
    float v;
    int p;
  } cases[] = {{3.00f, 0},   {3.30f, 0},  {3.35f, 1},  {3.50f, 5},    {3.60f, 10}, {3.62f, 14},
               {3.65f, 20},  {3.70f, 30}, {3.75f, 40}, {3.775f, 45},  {3.80f, 50}, {3.90f, 65},
               {3.925f, 69}, {4.00f, 80}, {4.03f, 83}, {4.10f, 90},   {4.20f, 100}, {4.35f, 100}};
  bool all = true;
  char line[64];
  for (const auto& c : cases) {
    int p = batteryPercentFor(c.v);
    all &= p == c.p;
    snprintf(line, sizeof(line), "%.3f V -> %d%% (mong %d) %s", c.v, p, c.p, p == c.p ? "DAT" : "LOI");
    log(line);
  }
  int prev = 0;
  bool rising = true;
  for (int mv = 3000; mv <= 4300; mv += 5) {
    int p = batteryPercentFor(mv / 1000.0f);
    rising &= p >= prev;
    prev = p;
  }
  log(rising ? "tang dan 3,0-4,3 V DAT" : "tang dan 3,0-4,3 V LOI");
  return all && rising;
}
