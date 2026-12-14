import sys
import time

import serial

port, seconds = sys.argv[1], float(sys.argv[2])
log = open(sys.argv[3], 'w', encoding='utf-8') if len(sys.argv) > 3 else None
with serial.Serial(port, 115200, timeout=0.2) as s:
    s.dtr = False
    s.rts = True
    time.sleep(0.1)
    s.rts = False
    start = time.time()
    while time.time() - start < seconds:
        line = s.readline()
        if line:
            text = f'{time.time() - start:7.1f} {line.decode("utf-8", "replace").rstrip()}'
            print(text, flush=True)
            if log:
                log.write(text + '\n')
                log.flush()
