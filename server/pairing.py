"""Approve a phone once on the PC. Only a hash of the phone's secret is stored."""
import asyncio
import hashlib
import ipaddress
import os
import socket
import subprocess
import sys
import time
from pathlib import Path

import psutil

_STORE = Path(os.environ.get("APPDATA", Path.home())) / "PcHwMonitor" / "phones.txt"
_TASK = "PcHwMonitor"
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


clients: dict[int, str] = {}  # live connections, id -> "ip since HH:MM"


def add_client(key: int, ip: str) -> None:
    clients[key] = f"{ip}   since {time.strftime('%H:%M')}"


def same_network(ip: str) -> bool:
    """True when the peer is on a subnet one of this PC's adapters is on."""
    try:
        addr = ipaddress.ip_address(ip)
    except ValueError:
        return True  # not an IP (test clients)
    if addr.is_loopback:
        return True
    for nic in psutil.net_if_addrs().values():
        for a in nic:
            if a.family == socket.AF_INET and a.netmask:
                if addr in ipaddress.ip_network(f"{a.address}/{a.netmask}", strict=False):
                    return True
    return False


def autostart_enabled() -> bool:
    return _schtasks("/query", "/tn", _TASK)


def set_autostart(on: bool) -> bool:
    """A logon task with highest rights starts the sensors without a UAC prompt."""
    if on:
        return _schtasks("/create", "/f", "/tn", _TASK, "/sc", "onlogon", "/rl", "highest",
                         "/tr", f'"{sys.executable}"')
    return _schtasks("/delete", "/f", "/tn", _TASK)


def _schtasks(*args: str) -> bool:
    if os.name != "nt":
        return False
    return subprocess.run(["schtasks", *args], capture_output=True,
                          creationflags=subprocess.CREATE_NO_WINDOW).returncode == 0
