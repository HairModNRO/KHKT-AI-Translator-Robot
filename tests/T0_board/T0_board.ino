const int LED_ONBOARD = 2;

void setup() {
  Serial.begin(115200);
  delay(1000);
  pinMode(LED_ONBOARD, OUTPUT);

  Serial.println();
  Serial.println("===== T0: KIEM TRA BO ESP32 =====");
  Serial.printf("Chip       : %s rev %d, %d nhan\n", ESP.getChipModel(), ESP.getChipRevision(), ESP.getChipCores());
  Serial.printf("Flash      : %u MB\n", ESP.getFlashChipSize() / (1024 * 1024));
  Serial.printf("RAM trong  : %u KB\n", ESP.getFreeHeap() / 1024);
  Serial.printf("Khoi RAM lien mach lon nhat: %u KB\n", heap_caps_get_largest_free_block(MALLOC_CAP_8BIT) / 1024);
  Serial.printf("PSRAM      : %u KB (0 la binh thuong voi bo nay)\n", ESP.getPsramSize() / 1024);
  Serial.println("=> Neu ban doc duoc dong nay: T0 DAT");
}

void loop() {
  static int count = 0;
  digitalWrite(LED_ONBOARD, HIGH);
  delay(500);
  digitalWrite(LED_ONBOARD, LOW);
  delay(500);
  Serial.printf("Dem: %d\n", ++count);
}
