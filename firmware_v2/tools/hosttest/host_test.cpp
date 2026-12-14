#include <stdio.h>
#include "rv_selftest.h"

static void printLine(const char* line) { puts(line); }

int main() {
  bool touch = touchSelfTest(printLine);
  bool battery = batterySelfTest(printLine);
  puts(touch && battery ? "HOST TEST DAT" : "HOST TEST LOI");
  return touch && battery ? 0 : 1;
}
