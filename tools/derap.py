"""Minimal reader for Arma rapified config.bin files. read(bytes) -> nested dict:
   {"__parent__": "Base", "name": value or {...class...}}. Arrays become lists; extern/delete classes are skipped."""
import struct


def _cint(b, i):
    v = 0; s = 0
    while True:
        c = b[i]; i += 1
        v |= (c & 0x7F) << s
        if c < 0x80: return v, i
        s += 7


def _cstr(b, i):
    j = b.index(b"\0", i)
    return b[i:j].decode("utf-8", "replace"), j + 1


def _array(b, i):
    n, i = _cint(b, i)
    out = []
    for _ in range(n):
        t = b[i]; i += 1
        if t in (0, 4): v, i = _cstr(b, i)
        elif t == 1: v = struct.unpack_from("<f", b, i)[0]; i += 4
        elif t == 2: v = struct.unpack_from("<i", b, i)[0]; i += 4
        elif t == 3: v, i = _array(b, i)
        elif t == 6: v = struct.unpack_from("<q", b, i)[0]; i += 8
        else: raise ValueError(f"array elem type {t}")
        out.append(v)
    return out, i


def _class(b, off, depth=0):
    parent, i = _cstr(b, off)
    n, i = _cint(b, i)
    d = {"__parent__": parent}
    for _ in range(n):
        t = b[i]; i += 1
        if t == 0:
            name, i = _cstr(b, i)
            o = struct.unpack_from("<I", b, i)[0]; i += 4
            d[name] = _class(b, o, depth + 1)
        elif t == 1:
            st = b[i]; i += 1
            name, i = _cstr(b, i)
            if st in (0, 4): v, i = _cstr(b, i)
            elif st == 1: v = struct.unpack_from("<f", b, i)[0]; i += 4
            elif st == 2: v = struct.unpack_from("<i", b, i)[0]; i += 4
            elif st == 6: v = struct.unpack_from("<q", b, i)[0]; i += 8
            else: raise ValueError(f"value subtype {st}")
            d[name] = v
        elif t == 2:
            name, i = _cstr(b, i)
            d[name], i = _array(b, i)
        elif t in (3, 4):
            name, i = _cstr(b, i)
            if t == 3 and name not in d: d[name] = {"__extern__": True}
        elif t == 5:
            i += 4
            name, i = _cstr(b, i)
            d[name], i = _array(b, i)
        else:
            raise ValueError(f"entry type {t} at {i}")
    return d


def read(b):
    if b[:4] != b"\0raP": raise ValueError("not rapified")
    return _class(b, 16)
