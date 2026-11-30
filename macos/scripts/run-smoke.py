"""Bound native smoke checks and capture the process stack if startup stalls."""
import pathlib
import subprocess
import sys

output = pathlib.Path(sys.argv[2])
output.mkdir(parents=True, exist_ok=True)
process = subprocess.Popen([sys.argv[1], "--smoke-test", str(output)])
try:
    sys.exit(process.wait(timeout=60))
except subprocess.TimeoutExpired:
    stack = output / "hang.txt"
    subprocess.run(["sample", str(process.pid), "1", "-file", str(stack)], check=False)
    if stack.exists():
        print(stack.read_text(errors="replace"), file=sys.stderr, flush=True)
    process.kill()
    process.wait()
    sys.exit("Native startup exceeded 60 seconds")
