import argparse
import hashlib
import struct
from pathlib import Path

SOURCE_HASH = "d99005f5c28366b6576eecf2deee714e420a8df54a7e8fd0ef8102d2bb46c491"
POINTER_BIAS = 0x140001400
STRING_START = 0x364C00
STRING_END = 0x439A00
TABLES = (
    (0x3A33F0, 0x3AD740),
    (0x3BEBB0, 0x3BED60),
    (0x3C8230, 0x3C8C68),
    (0x3E4680, 0x3E4CF8),
)


def load_source(path):
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != SOURCE_HASH:
        raise ValueError("Expected the original SAI 2 Alpha 2026-12-06 64-bit executable")
    return data


def read_string(data, pointer):
    if pointer == 0:
        return ""
    offset = pointer - POINTER_BIAS
    if not STRING_START <= offset < STRING_END or offset % 2:
        raise ValueError(f"Invalid string pointer: {pointer:#x}")
    for end in range(offset, STRING_END, 2):
        if data[end:end + 2] == b"\0\0":
            return data[offset:end].decode("utf-16le")
    raise ValueError(f"Unterminated string at {offset:#x}")


def read_records(data):
    records = []
    for start, end in TABLES:
        for offset in range(start, end, 24):
            key, text, kind = struct.unpack_from("<QQQ", data, offset)
            if kind != 0:
                records.append((offset, kind, read_string(data, key), read_string(data, text)))
    return records


def main():
    parser = argparse.ArgumentParser(description="Extract the English string catalog as TSV.")
    parser.add_argument("executable", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    records = read_records(load_source(args.executable))
    with args.output.open("w", encoding="utf-8") as stream:
        for index, (_, _, key, text) in enumerate(records):
            contents = text.replace("\n", "\\n").replace("\r", "\\r").replace("\t", "\\t")
            stream.write(f"{index:04}\t{key}\t{contents}\n")
    print(f"{len(records)} records, {sum(bool(r[3]) for r in records)} texts")


if __name__ == "__main__":
    main()
