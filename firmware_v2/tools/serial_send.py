import sys
import time

import serial

port, text, seconds = sys.argv[1], sys.argv[2], float(sys.argv[3])
s = serial.Serial()
s.port, s.baudrate, s.timeout = port, 115200, 0.2
s.dtr = s.rts = False
s.open()
s.write((text + '\n').encode())
end = time.time() + seconds
while time.time() < end:
    line = s.readline()
    if line:
        print(line.decode('utf-8', 'replace').rstrip(), flush=True)
s.close()
