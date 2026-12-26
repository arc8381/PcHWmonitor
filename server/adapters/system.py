import functools
import os
import subprocess
import time
from types import SimpleNamespace

from schema import DiskInfo, DriveInfo, NetInfo

_MB = 1024.0 * 1024.0

_PSEUDO_FS = {
    "proc", "sysfs", "devtmpfs", "tmpfs", "devpts", "cgroup", "cgroup2",
    "overlay", "squashfs", "fusectl", "securityfs", "debugfs", "pstore",
    "configfs", "autofs", "binfmt_misc", "mqueue", "hugetlbfs", "tracefs",
    "bpf", "ramfs", "efivarfs",
}


_VIRTUAL = ("loopback", "vethernet", "vmware", "virtualbox", "tailscale", "zerotier",
            "wireguard", "vpn", "tap-", "bluetooth", "isatap", "teredo")


@functools.lru_cache(maxsize=1)
def _drive_names() -> dict:
    """{'PhysicalDrive0': (model, 'C: D:')} from Windows; read once per run."""
    if os.name != "nt":
        return {}
    script = ("Get-Disk | ForEach-Object { $l = (Get-Partition -DiskNumber $_.Number -ErrorAction "
              "SilentlyContinue | Where-Object DriveLetter | ForEach-Object { \"$($_.DriveLetter):\" }) -join ' '; "
              "\"$($_.Number)|$($_.FriendlyName)|$l\" }")
    try:
        out = subprocess.run(["powershell", "-NoProfile", "-Command", script], capture_output=True,
                             text=True, timeout=20, creationflags=subprocess.CREATE_NO_WINDOW).stdout
        rows = (line.strip().split("|") for line in out.splitlines())
        return {f"PhysicalDrive{r[0]}": (r[1], r[2] or None) for r in rows if len(r) == 3}
    except Exception:
        return {}


class SystemAdapter:
    def __init__(self, interval: float = 1.0, _psutil=None):
        self._interval = interval
        if _psutil is None:
            import psutil as _psutil
        self._psutil = _psutil
        self._last = None
        self._last_time = None
        self._seen_devices: set[str] = set()

    def _usage_percent(self) -> float | None:
        total = 0
        used = 0
        self._seen_devices.clear()
        for part in self._psutil.disk_partitions(all=False):
            if part.fstype in _PSEUDO_FS:
                continue
            if part.device in self._seen_devices:
                continue
            self._seen_devices.add(part.device)
            try:
                usage = self._psutil.disk_usage(part.mountpoint)
            except Exception:
                continue
            total += usage.total
            used += usage.used
        if total <= 0:
            return None
        return round(used / total * 100.0, 1)

    def _net_counters(self):
        """Sum physical adapters only, so VPN/VM adapters don't double-count."""
        try:
            nics = self._psutil.net_io_counters(pernic=True)
            real = [c for n, c in nics.items() if not any(v in n.lower() for v in _VIRTUAL)]
            if real:
                return SimpleNamespace(bytes_recv=sum(c.bytes_recv for c in real),
                                       bytes_sent=sum(c.bytes_sent for c in real))
        except Exception:
            pass
        return self._psutil.net_io_counters()

    def _drives(self, now: float) -> list | None:
        try:
            counters = self._psutil.disk_io_counters(perdisk=True)
        except Exception:
            return None
        last, last_time = getattr(self, "_drive_last", ({}, None))
        self._drive_last = (counters, now)
        if last_time is None:
            return None
        dt = max(now - last_time, self._interval)
        names = _drive_names()
        drives = []
        for key in sorted(counters, key=lambda k: (len(k), k)):
            if key not in last:
                continue
            model, letters = names.get(key, (key, None))
            drives.append(DriveInfo(
                name=model, letters=letters,
                readMbPerSec=round(max(counters[key].read_bytes - last[key].read_bytes, 0) / _MB / dt, 3),
                writeMbPerSec=round(max(counters[key].write_bytes - last[key].write_bytes, 0) / _MB / dt, 3)))
        return drives or None

    def sample(self) -> tuple[DiskInfo | None, NetInfo | None]:
        try:
            io = self._psutil.disk_io_counters()
            net = self._net_counters()
            usage_pct = self._usage_percent()
        except Exception:
            return None, None

        now = time.monotonic()
        drives = self._drives(now)
        if self._last is None or self._last_time is None:
            self._last = (io, net)
            self._last_time = now
            return None, None

        dt = max(now - self._last_time, self._interval)
        last_io, last_net = self._last
        self._last = (io, net)
        self._last_time = now

        disk = DiskInfo(
            usagePct=usage_pct,
            drives=drives,
            readMbPerSec=round(max(io.read_bytes - last_io.read_bytes, 0) / _MB / dt, 3),
            writeMbPerSec=round(max(io.write_bytes - last_io.write_bytes, 0) / _MB / dt, 3),
        )
        net_info = NetInfo(
            downloadMbPerSec=round(max(net.bytes_recv - last_net.bytes_recv, 0) / _MB / dt, 3),
            uploadMbPerSec=round(max(net.bytes_sent - last_net.bytes_sent, 0) / _MB / dt, 3),
        )
        return disk, net_info