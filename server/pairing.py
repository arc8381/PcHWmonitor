"""Let a phone on the local network connect after one Yes on the PC."""
import asyncio
import ipaddress
import os
from pathlib import Path

_STORE = Path(os.environ.get("APPDATA", Path.home())) / "PcHwMonitor" / "approved.txt"
_denied: set[str] = set()
_lock = asyncio.Lock()


def _approved() -> set[str]:
    try:
        return set(_STORE.read_text(encoding="utf-8").split())
    except OSError:
        return set()


def _ask(ip: str) -> bool:
    import ctypes
    # Yes/No, question icon, default No, topmost.
    flags = 0x4 | 0x20 | 0x100 | 0x40000
    text = f"Allow the phone at {ip} to read this PC's hardware stats?"
    return ctypes.windll.user32.MessageBoxW(None, text, "PC HW Monitor", flags) == 6


async def approve(ip: str) -> bool:
    try:
        addr = ipaddress.ip_address(ip)
    except ValueError:
        return False
    if os.name != "nt" or not addr.is_private or addr.is_loopback:
        return False
    async with _lock:
        if ip in _approved():
            return True
        if ip in _denied:
            return False
        if not await asyncio.to_thread(_ask, ip):
            _denied.add(ip)
            return False
        _STORE.parent.mkdir(parents=True, exist_ok=True)
        with _STORE.open("a", encoding="utf-8") as f:
            f.write(ip + "\n")
        return True
