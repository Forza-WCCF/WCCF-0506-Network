"""Shared on-disk format of record_proxy.py recordings (WCCF 2005-06 match stream)."""
import struct

MAGIC = b"WCCFMR01"
END = b"WCCFEND1"
# magic, match port, peer IPv4 (4 bytes), wall clock ns at connect, monotonic ns at connect
HDR = struct.Struct("<8sH4sQQ")
# direction (0 = match.exe -> guest), monotonic ns since connect (arrival), byte length
REC = struct.Struct("<BQI")
# magic, monotonic ns since connect at close, down bytes, up bytes, clean close (1/0)
TRL = struct.Struct("<8sQQQB")
