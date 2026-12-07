import argparse
import hashlib
import json
import re
import struct
from pathlib import Path

from extract import SOURCE_HASH, load_source, read_records

SOURCE_DIR = Path(__file__).resolve().parent
FORMAT_TOKEN = re.compile(r"%(?:%|[-+#0]*\d*(?:\.\d+)?(?:I64|ll|h|l|z)?[diuoxXfFeEgGaAcCsSpPnP])")


def align(value, quantum):
    return (value + quantum - 1) // quantum * quantum


def digest(blob):
    return hashlib.sha256(blob).hexdigest()


def read_translations():
    translations = {}
    for path in sorted(SOURCE_DIR.glob("[0-9][0-9]-*.txt")):
        lines = path.read_text(encoding="utf-8").splitlines()
        if len(lines) % 2:
            raise ValueError(f"{path}: translation groups must contain a header and a value line")
        for header, line in zip(lines[::2], lines[1::2]):
            start, end = map(int, header.removeprefix("@").split("-"))
            entries = line.split("|")
            if len(entries) != end - start + 1:
                raise ValueError(f"{path} {header}: {len(entries)} translations")
            for index, value in enumerate(entries, start):
                if value != "~":
                    if index in translations:
                        raise ValueError(f"Duplicate translation for {index}")
                    translations[index] = value.replace(r"\n", "\n").replace(r"\t", "\t")
    for index in range(425, 435):
        translations[index] = f"将笔刷浓度设为 {(index - 424) * 10}"
    return translations


def make_patch(data, translations):
    records = read_records(data)
    pe, = struct.unpack_from("<I", data, 0x3C)
    section_count, = struct.unpack_from("<H", data, pe + 6)
    optional_header_size, = struct.unpack_from("<H", data, pe + 20)
    optional = pe + 24
    image_base, = struct.unpack_from("<Q", data, optional + 24)
    section_alignment, file_alignment = struct.unpack_from("<II", data, optional + 32)
    initial_data_size, = struct.unpack_from("<I", data, optional + 8)
    image_size, header_size = struct.unpack_from("<II", data, optional + 56)
    new_header = optional + optional_header_size + section_count * 40
    if new_header + 40 > header_size or any(data[new_header:new_header + 40]):
        raise ValueError("The PE header has no space for the translation section")
    if len(data) != align(len(data), file_alignment):
        raise ValueError("The PE file has unexpected trailing data")

    writes = []
    section_data = bytearray()
    translated_addresses = {}
    section_rva = align(image_size, section_alignment)
    for index, translation in sorted(translations.items()):
        offset, _, key, original = records[index]
        if not original or not translation or "\0" in translation:
            raise ValueError(f"Invalid translation for entry {index} {key}")
        if FORMAT_TOKEN.findall(original) != FORMAT_TOKEN.findall(translation):
            raise ValueError(f"Format placeholders differ in {index} {key}")
        if translation not in translated_addresses:
            translated_addresses[translation] = image_base + section_rva + len(section_data)
            section_data += translation.encode("utf-16le") + b"\0\0"
        writes.append((offset + 8, struct.pack("<Q", translated_addresses[translation])))

    # Use a Simplified Chinese UI typeface in the branch that previously selected Tahoma.
    font_instruction = 0x23AD4B
    if data[font_instruction:font_instruction + 7] != bytes.fromhex("48 8d 3d de cd 19 00"):
        raise ValueError("Unexpected UI font reference")
    font_rva = section_rva + len(section_data)
    section_data += "Microsoft YaHei UI".encode("utf-16le") + b"\0\0"
    next_instruction_rva = font_instruction + 7 + 0xC00
    writes.append((font_instruction + 3, struct.pack("<i", font_rva - next_instruction_rva)))

    virtual_size = len(section_data)
    raw_size = align(virtual_size, file_alignment)
    section_data.extend(b"\0" * (raw_size - virtual_size))
    writes.extend([
        (pe + 6, struct.pack("<H", section_count + 1)),
        (optional + 8, struct.pack("<I", initial_data_size + raw_size)),
        (optional + 56, struct.pack("<I", align(section_rva + virtual_size, section_alignment))),
        (new_header, struct.pack(
            "<8sIIIIIIHHI", b".zhcn", virtual_size, section_rva, raw_size,
            len(data), 0, 0, 0, 0, 0x40000040,
        )),
        (len(data), section_data),
    ])
    return sorted(writes)


def main():
    parser = argparse.ArgumentParser(description="Build the Simplified Chinese SAI 2 patch.")
    parser.add_argument("executable", type=Path)
    parser.add_argument("--output", type=Path, default=SOURCE_DIR.parent / "patch.json")
    args = parser.parse_args()
    data = load_source(args.executable)
    translations = read_translations()
    writes = make_patch(data, translations)
    end = 0
    patched = bytearray(data)
    for offset, value in writes:
        if offset < end or offset > len(patched):
            raise ValueError("Overlapping or out-of-range patch writes")
        end = offset + len(value)
        patched[offset:end] = value
    payload = {
        "sourceSha256": SOURCE_HASH,
        "sourceSize": len(data),
        "patchedSha256": digest(patched),
        "patchedSize": len(patched),
        "translationCount": len(translations),
        "writes": [[offset, value.hex()] for offset, value in writes],
    }
    args.output.write_text(json.dumps(payload, separators=(",", ":")), encoding="ascii")
    print(f"{len(translations)} translated entries; patched SHA-256: {payload['patchedSha256']}")


if __name__ == "__main__":
    main()
