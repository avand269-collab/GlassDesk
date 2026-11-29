"""Uebersetzt LiquidGlass.hlsl mit dem in Windows enthaltenen d3dcompiler_47.dll."""
import ctypes
import os
from ctypes import POINTER, byref, c_char_p, c_size_t, c_uint, c_void_p

here = os.path.dirname(os.path.abspath(__file__))
source = open(os.path.join(here, "LiquidGlass.hlsl"), "rb").read()
compiler = ctypes.WinDLL("d3dcompiler_47.dll")
compiler.D3DCompile.argtypes = [c_char_p, c_size_t, c_char_p, c_void_p, c_void_p, c_char_p, c_char_p, c_uint, c_uint, POINTER(c_void_p), POINTER(c_void_p)]


def blob(ptr):
    vtable = ctypes.cast(ptr, POINTER(POINTER(c_void_p))).contents
    get_pointer = ctypes.WINFUNCTYPE(c_void_p, c_void_p)(vtable[3])
    get_size = ctypes.WINFUNCTYPE(c_size_t, c_void_p)(vtable[4])
    return ctypes.string_at(get_pointer(ptr), get_size(ptr))


code, errors = c_void_p(), c_void_p()
OPTIMIZE_3 = 1 << 15
hr = compiler.D3DCompile(source, len(source), b"LiquidGlass.hlsl", None, None, b"main", b"ps_3_0", OPTIMIZE_3, 0, byref(code), byref(errors))
if errors.value:
    print(blob(errors).decode(errors="replace"))
if hr != 0:
    raise SystemExit(f"Fehler 0x{hr & 0xFFFFFFFF:08X}")
data = blob(code)
open(os.path.join(here, "LiquidGlass.ps"), "wb").write(data)
print("LiquidGlass.ps:", len(data), "Byte")
