"""Approve a phone once on the PC. Only a hash of the phone's secret is stored."""
import asyncio
import hashlib
import ipaddress
import os
from pathlib import Path

_STORE = Path(os.environ.get("APPDATA", Path.home())) / "PcHwMonitor" / "phones.txt"
_denied: set[str] = set()
_lock = asyncio.Lock()
PIN = ""  # certificate fingerprint, set at startup so the user can compare it


def _approved() -> set[str]:
    try:
        return set(_STORE.read_text(encoding="utf-8").split())
    except OSError:
        return set()


def _ask(ip: str) -> bool:
    import ctypes
    # Yes/No, question icon, default No, topmost.
    flags = 0x4 | 0x20 | 0x100 | 0x40000
    text = (f"Allow the phone at {ip} to read this PC's hardware stats?\n\n"
            f"The phone's certificate prompt must show:\n{PIN}")
    return ctypes.windll.user32.MessageBoxW(None, text, "PC HW Monitor", flags) == 6


async def approve(ip: str, secret: str) -> bool:
    if os.name != "nt" or len(secret) < 32:
        return False
    key = hashlib.sha256(secret.encode("utf-8", "surrogatepass")).hexdigest()
    async with _lock:
        if key in _approved():
            return True
        if key in _denied:
            return False
        if not await asyncio.to_thread(_ask, ip):
            _denied.add(key)
            return False
        _STORE.parent.mkdir(parents=True, exist_ok=True)
        with _STORE.open("a", encoding="utf-8") as f:
            f.write(key + "\n")
        return True


def is_outside_lan(ip: str) -> bool:
    try:
        return ipaddress.ip_address(ip).is_global
    except ValueError:
        return False
