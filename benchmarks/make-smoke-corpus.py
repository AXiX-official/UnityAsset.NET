"""Write a deterministic format-17 SerializedFile with an embedded synthetic type tree."""

import argparse
import hashlib
import struct
from pathlib import Path


def make_file(count):
    fields = [
        (0, "FlareLayer", "Base", -1),
        (1, "int", "m_Index", 4),
        (1, "vector", "m_Samples", -1),
        (2, "Array", "Array", -1),
        (3, "int", "size", 4),
        (3, "float", "data", 4),
    ]
    strings = bytearray()
    nodes = bytearray()
    for index, (level, kind, name, size) in enumerate(fields):
        type_offset = len(strings)
        strings.extend(kind.encode() + b"\0")
        name_offset = len(strings)
        strings.extend(name.encode() + b"\0")
        nodes.extend(struct.pack("<HBBIIiII", 1, level, int(kind == "Array"),
                                 type_offset, name_offset, size, index, 0))

    metadata = bytearray(b"2018.4.0f1\0")
    metadata.extend(struct.pack("<i?i", 19, True, 1))  # Windows, embedded tree, one type
    metadata.extend(struct.pack("<i?h", 124, False, -1))  # FlareLayer, no script
    metadata.extend(hashlib.sha256(nodes + strings).digest()[:16])
    metadata.extend(struct.pack("<ii", len(fields), len(strings)) + nodes + strings)
    metadata.extend(struct.pack("<i", count))
    metadata.extend(bytes(-len(metadata) % 4))
    payload = bytearray()
    samples = struct.pack("<64f", *range(64))
    for index in range(count):
        obj = struct.pack("<ii", index, 64) + samples
        metadata.extend(struct.pack("<qIII", index + 1, len(payload), len(obj), 0))
        payload.extend(obj)
    metadata.extend(struct.pack("<ii", 0, 0) + b"\0")  # scripts, externals, user info
    header_size = 20
    data_offset = (header_size + len(metadata) + 15) & ~15
    header = struct.pack(">IIII4x", len(metadata), data_offset + len(payload), 17, data_offset)
    return header + metadata + bytes(data_offset - header_size - len(metadata)) + payload


def make_bundle(serialized):
    # UnityFS v6 stores the block table and directory directly after the header.
    block_size = 128 * 1024
    block_count = (len(serialized) + block_size - 1) // block_size
    info = bytearray(16)  # optional uncompressed-data hash
    info.extend(struct.pack(">I", block_count))
    for offset in range(0, len(serialized), block_size):
        size = min(block_size, len(serialized) - offset)
        info.extend(struct.pack(">IIH", size, size, 0))
    info.extend(struct.pack(">IQQI", 1, 0, len(serialized), 4) + b"smoke.assets\0")
    prefix = b"UnityFS\0" + struct.pack(">I", 6) + b"5.x.x\x002018.4.0f1\0"
    total = len(prefix) + struct.calcsize(">QIII") + len(info) + len(serialized)
    return prefix + struct.pack(">QIII", total, len(info), len(info), 0x40) + info + serialized


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--objects", type=int, default=256)
    parser.add_argument("--bundle", action="store_true", help="wrap the serialized file in an uncompressed UnityFS bundle")
    args = parser.parse_args()
    if args.objects < 1:
        parser.error("--objects must be positive")
    args.directory.mkdir(parents=True, exist_ok=True)
    serialized = make_file(args.objects)
    name = "smoke.bundle" if args.bundle else "smoke.assets"
    with (args.directory / name).open("xb") as output:
        output.write(make_bundle(serialized) if args.bundle else serialized)
