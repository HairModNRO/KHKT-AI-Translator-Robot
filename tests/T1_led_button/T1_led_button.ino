const int BTN_A = 26;
const int BTN_B = 27;
const int LED_RED = 16;
const int LED_GREEN = 17;

const unsigned long DEBOUNCE_MS = 30;

struct Button {
  int pin;
  const char* name;
  int ledPin;
  bool pressed;
  bool lastRaw;
  unsigned long lastChange;
};

Button buttons[] = {
  {BTN_A, "Nut A (Viet->Anh)", LED_RED, false, HIGH, 0},
  {BTN_B, "Nut B (Anh->Viet)", LED_GREEN, false, HIGH, 0},
};

void setup() {
  Serial.begin(115200);
  delay(1000);
  for (Button& b : buttons) {
    pinMode(b.pin, INPUT_PULLUP);
    pinMode(b.ledPin, OUTPUT);
    digitalWrite(b.ledPin, LOW);
  }

  Serial.println();
  Serial.println("===== T1: LED + NUT NHAN =====");

  for (int i = 0; i < 3; i++) {
    digitalWrite(LED_RED, HIGH);
    digitalWrite(LED_GREEN, HIGH);
    delay(200);
    digitalWrite(LED_RED, LOW);
    digitalWrite(LED_GREEN, LOW);
    delay(200);
  }
  Serial.println("Vua nhay 2 LED 3 lan. Neu LED nao khong sang -> kiem tra chieu LED / tro 330.");
  Serial.println("Gio hay giu nut A, roi nut B.");
}

void loop() {
  unsigned long now = millis();
  for (Button& b : buttons) {
    bool raw = digitalRead(b.pin);
    if (raw != b.lastRaw) {
      b.lastRaw = raw;
      b.lastChange = now;
    }
    bool isPressed = (raw == LOW);
    if (now - b.lastChange >= DEBOUNCE_MS && isPressed != b.pressed) {
      b.pressed = isPressed;
      digitalWrite(b.ledPin, b.pressed ? HIGH : LOW);
      Serial.printf("%s: %s\n", b.name, b.pressed ? "NHAN" : "THA");
    }
  }
}
