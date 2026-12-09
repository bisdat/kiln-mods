"""Copy one Enshrouded base to a separate world save at its original coordinates."""

import argparse
from collections import Counter
from compression import zstd
from dataclasses import dataclass
import os
from pathlib import Path
import struct
import sys
import tempfile


# XXH3 routines adapted from release 1.0.0,
# commit 7c13153f4fc818c4dbd36642ada61e916d2d9a6f.
# MIT License
#
# Copyright (c) 2026 Tobas
#
# Permission is hereby granted, free of charge, to any person obtaining a copy
# of this software and associated documentation files (the "Software"), to deal
# in the Software without restriction, including without limitation the rights
# to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
# copies of the Software, and to permit persons to whom the Software is
# furnished to do so, subject to the following conditions:
#
# The above copyright notice and this permission notice shall be included in all
# copies or substantial portions of the Software.
#
# THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
# IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
# FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
# AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
# LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
# OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
# SOFTWARE.

M64 = (1 << 64) - 1
P32_1, P32_2, P32_3 = 0x9E3779B1, 0x85EBCA77, 0xC2B2AE3D
P64_1, P64_2, P64_3, P64_4, P64_5 = (0x9E3779B185EBCA87, 0xC2B2AE3D27D4EB4F, 0x165667B19E3779F9,
                                    0x85EBCA77C2B2AE63, 0x27D4EB2F165667C5)
SECRET = bytes.fromhex(
    'b8fe6c3923a44bbe7c01812cf721ad1cded46de9839097db7240a4a4b7b3671fcb79e64eccc0e578825ad07dccff7221'
    'b8084674f743248ee03590e6813a264c3c2852bb91c300cb88d0658b1b532ea371644897a20df94e3819ef46a9deacd8'
    'a8fa763fe39c343ff9dcbbc7c70b4f1d8a51e04bcdb45931c89f7ec9d9787364eac5ac8334d3ebc3c581a0fffa1363eb'
    '170ddd51b7f0da49d316552629d4689e2b16be587d47a1fc8ff8b8d17ad031ce45cb3a8f95160428afd7fbcabb4b407e')


def _r64(b, i):
    return struct.unpack_from('<Q', b, i)[0]
def _r32(b, i):
    return struct.unpack_from('<I', b, i)[0]


def _avalanche(h):
    h ^= h >> 37
    h = (h * 0x165667919E3779F9) & M64
    return h ^ (h >> 32)


def _xxh64_avalanche(h):
    h ^= h >> 33
    h = (h * P64_2) & M64
    h ^= h >> 29
    h = (h * P64_3) & M64
    return h ^ (h >> 32)


def _mul_fold(a, b):
    p = a * b
    return (p & M64) ^ (p >> 64)


def _mix16(b, i, s, si, seed=0):
    lo, hi = _r64(b, i), _r64(b, i + 8)
    return _mul_fold(lo ^ ((_r64(s, si) + seed) & M64), hi ^ ((_r64(s, si + 8) - seed) & M64))


def xxh3_64(data, secret=None):
    s = secret or SECRET
    n = len(data)
    if n <= 16:
        if n > 8:
            lo = _r64(data, 0) ^ ((_r64(s, 24) ^ _r64(s, 32)) & M64)
            hi = _r64(data, n - 8) ^ ((_r64(s, 40) ^ _r64(s, 48)) & M64)
            acc = (n + _bswap64(lo) + hi + _mul_fold(lo, hi)) & M64
            return _avalanche(acc)
        if n >= 4:
            i1, i2 = _r32(data, 0), _r32(data, n - 4)
            bitflip = (_r64(s, 8) ^ _r64(s, 16)) & M64
            inp = (i2 + (i1 << 32)) & M64
            k = inp ^ bitflip
            k ^= ((k << 49) | (k >> 15)) & M64 ^ ((k << 24) | (k >> 40)) & M64
            k = (k * 0x9FB21C651E98DF25) & M64
            k ^= (k >> 35) + n
            k = (k * 0x9FB21C651E98DF25) & M64
            return k ^ (k >> 28)
        if n > 0:
            c1, c2, c3 = data[0], data[n >> 1], data[n - 1]
            comb = (c1 << 16) | (c2 << 24) | c3 | (n << 8)
            bitflip = (_r32(s, 0) ^ _r32(s, 4)) & 0xFFFFFFFF
            return _xxh64_avalanche((comb ^ bitflip) & M64)
        return _xxh64_avalanche(_r64(s, 56) ^ _r64(s, 64))
    if n <= 128:
        acc = (n * P64_1) & M64
        if n > 32:
            if n > 64:
                if n > 96:
                    acc += _mix16(data, 48, s, 96)
                    acc += _mix16(data, n - 64, s, 112)
                acc += _mix16(data, 32, s, 64)
                acc += _mix16(data, n - 48, s, 80)
            acc += _mix16(data, 16, s, 32)
            acc += _mix16(data, n - 32, s, 48)
        acc += _mix16(data, 0, s, 0)
        acc += _mix16(data, n - 16, s, 16)
        return _avalanche(acc & M64)
    if n <= 240:
        acc = (n * P64_1) & M64
        for i in range(8):
            acc += _mix16(data, 16 * i, s, 16 * i)
        acc = _avalanche(acc & M64)
        for i in range(8, n // 16):
            acc += _mix16(data, 16 * i, s, 16 * (i - 8) + 3)
        acc += _mix16(data, n - 16, s, 136 - 17)
        return _avalanche(acc & M64)
    # Long inputs are accumulated in 64-byte stripes.
    acc = [P32_3, P64_1, P64_2, P64_3, P64_4, P32_2, P64_5, P32_1]
    stripes_per_block = (len(s) - 64) // 8
    block_len = 64 * stripes_per_block

    def accumulate(off, nstripes):
        for st in range(nstripes):
            ip, sp = off + 64 * st, 8 * st
            for i in range(8):
                dv = _r64(data, ip + 8 * i)
                dk = dv ^ _r64(s, sp + 8 * i)
                acc[i ^ 1] = (acc[i ^ 1] + dv) & M64
                acc[i] = (acc[i] + (dk & 0xFFFFFFFF) * (dk >> 32)) & M64

    def scramble():
        for i in range(8):
            a = acc[i]
            a ^= a >> 47
            a ^= _r64(s, len(s) - 64 + 8 * i)
            acc[i] = (a * P32_1) & M64

    nb_blocks = (n - 1) // block_len
    for b in range(nb_blocks):
        accumulate(b * block_len, stripes_per_block)
        scramble()
    nstripes = ((n - 1) - block_len * nb_blocks) // 64
    accumulate(nb_blocks * block_len, nstripes)
    # The final stripe uses a different secret offset.
    ip, sp = n - 64, len(s) - 64 - 7
    for i in range(8):
        dv = _r64(data, ip + 8 * i)
        dk = dv ^ _r64(s, sp + 8 * i)
        acc[i ^ 1] = (acc[i ^ 1] + dv) & M64
        acc[i] = (acc[i] + (dk & 0xFFFFFFFF) * (dk >> 32)) & M64
    res = (n * P64_1) & M64
    for i in range(4):
        res += _mul_fold(acc[2 * i] ^ _r64(s, 11 + 16 * i), acc[2 * i + 1] ^ _r64(s, 11 + 16 * i + 8))
    return _avalanche(res & M64)


def _bswap64(x):
    return int.from_bytes(x.to_bytes(8, 'little'), 'big')



def require(condition, message):
    if not condition:
        raise ValueError(message)


@dataclass(frozen=True)
class Zone:
    name: str
    guid: bytes
    mn: tuple
    mx: tuple
    version: int


def sections(data):
    offset, count = struct.unpack_from('<II', data, 40)
    start = 40 + offset
    require(48 <= start <= len(data) - count * 20, 'Invalid section directory')
    for pos in range(start, start + count * 20, 20):
        relative, length, block, size, checksum = struct.unpack_from('<5I', data, pos)
        name = pos + relative
        require(start + count * 20 <= name <= len(data) - length and
                48 <= block <= start - size, 'Section outside save bounds')
        yield data[name:name + length].decode(), block, size, checksum


def section_block(data, name):
    for key, offset, size, _ in sections(data):
        if name == key:
            return data[offset:offset + size]
    raise ValueError(f'Missing section: {name}')


def zones_exact(data):
    zones = []
    for name, offset, length, _ in sections(data):
        if data[offset + 8] == 2:
            require(length >= 59, f'Incomplete base block: {name}')
            low = struct.unpack_from('<3i', data, offset + 30)
            high = struct.unpack_from('<3i', data, offset + 42)
            zones.append(Zone(name, bytes(data[offset + 14:offset + 30]), low, high, data[offset + 58]))
    return zones


def unpack_block(block):
    return block[:14], zstd.decompress(block[14:])


def pack_block(header, payload):
    return header + zstd.compress(bytes(payload), level=3)


class Snapping:
    """Building pieces are grouped by a pair of region coordinates."""
    def __init__(self, raw):
        require(raw[:4] == b'SBV2', 'Unsupported building-piece format')
        count = struct.unpack_from('<H', raw, 4)[0]
        cursor = 6
        self.bases = []
        for _ in range(count):
            x, z, size = struct.unpack_from('<HHI', raw, cursor)
            cursor += 8
            end = cursor + size * 20
            require(end <= len(raw), 'Truncated building pieces')
            self.bases.append({'ox': x, 'oz': z,
                               'entries': [raw[i:i+20] for i in range(cursor, end, 20)]})
            cursor = end
        self.tail = raw[cursor:]

    def serialize(self):
        result = bytearray(b'SBV2' + struct.pack('<H', len(self.bases)))
        for region in self.bases:
            rows = region['entries']
            result.extend(struct.pack('<HHI', region['ox'], region['oz'], len(rows)))
            result.extend(b''.join(rows))
        return bytes(result) + self.tail


def parse_custom_strings(block):
    count = struct.unpack_from('<I', block, 14)[0]
    rows = []
    cursor = 18
    for _ in range(count):
        key, size = struct.unpack_from('<QI', block, cursor)
        cursor += 12
        rows.append((key, block[cursor:cursor+size].decode()))
        cursor += size
    require(cursor == len(block), 'Invalid custom name table')
    return block[:14], rows


def build_custom_strings(header, entries):
    result = bytearray(header + struct.pack('<I', len(entries)))
    for key, name in entries:
        encoded = name.encode()
        result.extend(struct.pack('<QI', key, len(encoded)) + encoded)
    return bytes(result)


SECTION_ORDER_14 = [bytes.fromhex(value) for value in (
    'cf6194c0 7d6b8b34 18473db2 adef0770 30c9f486 2b21dfb0 67b265b2 '
    'c440638f 91d9f3d9 e9c572de e8562fd9 b05635d6 3268c58d 18a91d40').split()]


def read_world(data):
    require(data.startswith(b'SV2C') and len(data) == struct.unpack_from('<I', data, 8)[0],
            'Invalid SV2C save header or file length')
    blocks = {}
    for name, offset, size, checksum in sections(data):
        block = data[offset:offset + size]
        require(name not in blocks and len(block) == size and block.startswith(b'S2BH'),
                f'Invalid or duplicate section: {name}')
        require(xxh3_64(block) & 0xffffffff == checksum, f'Checksum mismatch: {name}')
        blocks[name] = block
    require('world_metadata' in blocks, 'Expected a world save')
    return blocks


def encode_world(header, blocks):
    result = bytearray(header)
    entries = []
    for name, block in blocks.items():
        entries.append((name.encode(), len(result), len(block), xxh3_64(block) & 0xffffffff))
        result.extend(block)
    result.extend(bytes(-len(result) % 16))
    table_offset = len(result)
    names = bytearray()
    for i, (name, offset, size, checksum) in enumerate(entries):
        relative = 20 * (len(entries) - i) + len(names)
        result.extend(struct.pack('<5I', relative, len(name), offset, size, checksum))
        names.extend(name)
    result.extend(names)
    struct.pack_into('<I', result, 8, len(result))
    struct.pack_into('<II', result, 40, table_offset - 40, len(entries))
    require(read_world(result) == blocks, 'Output section verification failed')
    return result


def entity_containers(blocks, zones, altar_names=None):
    """Validate the altar table; keep every compressed container in its own template namespace."""
    names = sorted(name for name in blocks if name.startswith('entity_chunk'))
    require(names and names == [f'entity_chunk{i:02d}' for i in range(len(names))],
            'Missing or nonconsecutive entity containers')
    altar_ids = []
    containers = []
    all_empty = True
    empty_sections = b''.join(signature + bytes(2) for signature in SECTION_ORDER_14)
    for name in names:
        block = blocks[name]
        _, raw = unpack_block(block)
        templates = struct.unpack_from('<H', raw)[0]
        offset = 2 + 16 * templates
        require(raw[offset:offset + 5] == bytes([len(SECTION_ORDER_14)]) + SECTION_ORDER_14[0],
                f'Unsupported entity format in {name}')
        offset += 1
        all_empty = all_empty and raw[offset:] == empty_sections
        groups = struct.unpack_from('<H', raw, offset + 4)[0]
        offset += 6
        for _ in range(groups):
            count = struct.unpack_from('<I', raw, offset + 3)[0]
            offset += 7
            require(count > 0 and offset + 39 * count <= len(raw), 'Invalid altar record count')
            for _ in range(count):
                guid = raw[offset + 14:offset + 30]
                altar_ids.append(guid)
                if altar_names is not None:
                    altar_names[guid] = struct.unpack_from('<Q', raw, offset + 31)[0]
                offset += 39
        require(raw[offset:offset + 4] == SECTION_ORDER_14[1], 'Unexpected altar record layout')
        containers.append(block)
    require(sorted(altar_ids) == sorted(zone.guid for zone in zones), 'Altar IDs and terrain zones disagree')
    return containers, all_empty


class EntityReader:
    """Read v24 component lengths, retaining the original bytes and template indices."""

    def __init__(self, raw):
        self.raw = raw
        self.pos = 0
        self.name_id = None

    def take(self, size):
        end = self.pos + size
        require(end <= len(self.raw), 'Truncated entity container')
        data = self.raw[self.pos:end]
        self.pos = end
        return data

    def number(self, size=1):
        return int.from_bytes(self.take(size), 'little')

    def fields(self, flags, widths):
        require(flags < 1 << len(widths), f'Unsupported entity field mask {flags:#x}')
        self.take(sum(width for bit, width in enumerate(widths) if flags & (1 << bit)))

    def inventory(self):
        for _ in range(self.number()):
            self.item()

    def item(self):
        self.take(7)  # slot, item type, quantity
        self.fields(self.number(), (1, 8, 8, 4, 2, 5))

    def connections(self):
        count = self.number()
        require(1 <= count <= 8, 'Invalid entity connection count')
        self.take(10 * count)

    def components(self, section):
        if section == 1:
            self.take(1)
            flags = self.number()
            require(flags < 8, 'Unsupported extended survivor state')
            self.fields(flags & 1, (4,))
            if flags & 2:
                self.take(1)
                self.inventory()
            if flags & 4:
                self.take(37)
        elif section == 2:
            flags = self.number()
            self.fields(flags & 7, (4, 0, 1))
            if flags & 8:
                self.name_id = self.number(8)
            self.fields(flags >> 4, (1,))
            self.take(1)
            self.inventory()
        elif section == 3:
            if self.number():
                self.take(4)
            if self.number():
                self.take(8)
            self.take(5)
            for recipe_list in range(2):
                count = self.number()
                require(count <= 4, 'Invalid station recipe count')
                self.take(count * 5)
                if recipe_list == 0:
                    self.take(4)
            self.take(19)
            self.inventory()
        elif section in (4, 5):
            flags = self.number()
            if section == 5:
                require(flags < 64, 'Unsupported equipment state')
                for _ in range((flags & 31).bit_count()):
                    self.item()
                flags >>= 5
            require(flags < 2, 'Unsupported mannequin state')
            if flags:
                self.fields(self.number(), (1, 0, 0, 0, 0))
                self.take(12)
        elif section == 6:
            flags = self.number()
            # Creature state fields.
            self.fields(flags, (8, 1, 1, 1))
        elif section == 7:
            if self.number():
                self.take(4)
            self.name_id = self.number(8)
        elif section == 8:
            self.take(1)
            flags = self.number(2)
            self.fields(flags & 1, (4,))
            if flags & 2:
                self.take(5)
            if flags & 4:
                self.connections()
            if flags & 8:
                self.name_id = self.number(8)
            self.fields((flags >> 4) & 3, (1, 4))
            if flags & 64:
                kind = self.number()
                require(kind <= 2, 'Unsupported light state')
                self.take((8, 16, 4)[kind])
            self.fields(flags >> 7, (13, 5, 4))
        elif section == 9:
            self.take(8)
            self.fields(self.number(), (1, 1))
        elif section == 10:
            self.take(9)
            self.inventory()
        elif section == 11:
            flags = self.number()
            self.fields(flags & 7, (8, 4, 1))
            if flags & 8:
                self.name_id = self.number(8)
            require(flags < 32, 'Unsupported extended entity state')
            if flags & 16:
                self.take(5)
        elif section == 12:
            self.take(1)
            self.fields(self.number(), (4, 9))
        elif section == 13:
            flags = self.number()
            self.fields(flags & 1, (4,))
            if flags & 2:
                self.connections()
            self.fields(flags >> 2, (1, 4, 4))
        else:
            raise ValueError(f'Unsupported populated entity section {section}')

    def select(self, zone):
        templates = self.number(2)
        self.take(16 * templates)
        require(self.number() == len(SECTION_ORDER_14), 'Expected 14 entity sections')
        result = bytearray(self.raw[:self.pos])
        selected_count = 0
        name_ids = set()
        for index, signature in enumerate(SECTION_ORDER_14):
            require(self.take(4) == signature, f'Unexpected entity section {index}')
            groups = []
            for _ in range(self.number(2)):
                cell = self.take(3)
                count = self.number(4)
                require(count > 0, 'Empty entity group')
                records = []
                for _ in range(count):
                    self.name_id = None
                    start = self.pos
                    packed = self.number(8)
                    self.take(6)  # rotation and scale
                    if index == 0:
                        keep = self.take(16) == zone.guid
                        self.take(1)
                        self.name_id = self.number(8)
                    else:
                        require(self.number(2) < templates, f'Invalid template in section {index}')
                        self.components(index)
                        position = tuple(cell[k] * 256 + ((packed >> (21*k)) & 0x1fffff) // 8192
                                         for k in range(3))
                        keep = all(lo <= p < hi for lo, p, hi in zip(zone.mn, position, zone.mx))
                    if keep:
                        if self.name_id is not None:
                            name_ids.add(self.name_id)
                        records.append(self.raw[start:self.pos])
                if records:
                    groups.append(cell + struct.pack('<I', len(records)) + b''.join(records))
                    selected_count += len(records)
            result.extend(signature + struct.pack('<H', len(groups)) + b''.join(groups))
        require(self.pos == len(self.raw), 'Trailing entity data')
        return result, selected_count, name_ids


def intersects(low, high, zone):
    return all(a < d and c < b for a, b, c, d in zip(low, high, zone.mn, zone.mx))


def select_pieces(block, zone, others, targets):
    header, raw = unpack_block(block)
    snapping = Snapping(raw)
    selected = []
    for region in snapping.bases:
        rows = []
        for row in region['entries']:
            low = (region['ox'] * 128 + row[10], int.from_bytes(row[8:10], 'little'),
                   region['oz'] * 128 + row[11])
            high = tuple(x + size for x, size in zip(low, row[12:15]))
            require(all(a < b for a, b in zip(low, high)), 'Invalid building-piece dimensions')
            if intersects(low, high, zone):
                require(not any(intersects(low, high, other) for other in others),
                        'Building piece spans two source bases')
                require(not any(intersects(low, high, target) for target in targets),
                        'Building piece extends into an existing target base')
                rows.append(row)
        if rows:
            selected.append({**region, 'entries': rows})
    snapping.bases = selected
    snapping.tail = b''  # Unused buffer after the counted SBV2 regions
    return pack_block(header, snapping.serialize())


def select_source(incoming, containers, zone, others, targets):
    require(all(z.version == 6 and all(a < b for a, b in zip(z.mn, z.mx))
                for z in [zone, *others]), 'Invalid or unsupported source base bounds')
    require(not any(intersects(zone.mn, zone.mx, other) for other in others),
            'Selected base overlaps another source base')
    incoming['snapping'] = select_pieces(incoming['snapping'], zone, others, targets)
    selected = []
    names = {}
    if 'custom_strings' in incoming:
        name_header, entries = parse_custom_strings(incoming.pop('custom_strings'))
        names = dict(entries)
    referenced = set()
    for container in containers:
        header, raw = unpack_block(container)
        require(int.from_bytes(header[10:14], 'little') == 24, 'Selection requires v24 entities')
        payload, count, name_ids = EntityReader(raw).select(zone)
        if count:
            selected.append(pack_block(header, payload))
            referenced.update(names.keys() & name_ids)
    if referenced:
        incoming['custom_strings'] = build_custom_strings(
            name_header, [(k, v) for k, v in names.items() if k in referenced])
    entity_containers({f'entity_chunk{i:02d}': b for i, b in enumerate(selected)}, [zone])
    return selected


def merge_pieces(source, target):
    head, raw = unpack_block(target)
    src_head, src_raw = unpack_block(source)
    require(head == src_head, 'Snapping block versions differ')
    existing = Snapping(raw)
    incoming = Snapping(src_raw)
    regions = {(b['ox'], b['oz']) for b in existing.bases}
    require(all((b['ox'], b['oz']) not in regions for b in incoming.bases),
            'Source and target share a snapping region')
    if not existing.bases:
        return source
    existing.bases.extend(incoming.bases)
    return pack_block(head, existing.serialize())


def pieces(block):
    return Snapping(unpack_block(block)[1])


def verify_transfer(result, incoming, existing, zone, targets, new_slot, containers):
    output = read_world(result)
    actual = [output[name] for name in sorted(output) if name.startswith('entity_chunk')]
    require(actual == containers, 'Entity container bytes or ordering changed')
    require(output[new_slot] == incoming[zone.name], 'Source terrain, bounds or altar ID changed')
    for old in targets:
        require(output[old.name] == existing[old.name], f'Existing terrain changed: {old.name}')
    require(output['world_metadata'] == existing['world_metadata'] and
            output.get('world_knowledge') == existing.get('world_knowledge'),
            'Target world metadata or quest knowledge changed')
    old = pieces(existing['snapping']).bases
    added = pieces(incoming['snapping']).bases
    require(pieces(output['snapping']).bases == old + added, 'Building-piece records differ')
    total = sum(len(region['entries']) for region in old + added)
    changed = [name for name in output if output[name] != existing.get(name)]
    previous = sum(len(region['entries']) for region in old)
    return previous, total, changed


def world_name(block):
    # SV2C world_metadata v3 stores a length-prefixed UTF-8 name.
    require(len(block) >= 75 and block[10:12] == b'\x03\x00', 'Unsupported world metadata')
    size = struct.unpack_from('<I', block, 71)[0]
    require(0 < size <= len(block) - 75, 'Invalid world name length')
    return block[75:75 + size].decode('utf-8')


def catalog(steam_root):
    local = steam_root / 'steamapps/compatdata/1203620/pfx/drive_c/users/steamuser/Saved Games'
    folders = [('Local', local / 'keen games/Enshrouded/default')]
    folders.extend(('Steam', path) for path in sorted(steam_root.glob('userdata/*/1203620/remote')))
    entries = []
    for location, folder in folders:
        for path in sorted(folder.glob('world*.ksd')):
            slot = path.stem.removeprefix('world')
            if not slot.isdecimal():
                continue
            try:
                data = path.read_bytes()
                metadata = section_block(data, 'world_metadata')
                entries.append((location, int(slot) + 1, world_name(metadata), path))
            except (ValueError, OSError, KeyError, struct.error) as exc:
                print(f'Skipping {path}: {exc}', file=sys.stderr)
    return entries


def label(entry):
    location, slot, name, path = entry
    return f'{name} | {location} slot {slot} | {path}'


def resolve_world(selector, entries):
    path = Path(selector).expanduser()
    if path.is_file():
        return path.resolve()
    matches = [item for item in entries if item[2].casefold() == selector.casefold() or
               f'{item[0]}:{item[1]}'.casefold() == selector.casefold()]
    require(matches, f'World not found: {selector}')
    require(len(matches) == 1, 'Ambiguous world; select by full path or unique slot:\n' +
            '\n'.join(label(item) for item in matches))
    return matches[0][3]


def describe(data):
    zones = zones_exact(data)
    count = sum(len(r['entries']) for r in pieces(section_block(data, 'snapping')).bases)
    dimensions = [' × '.join(f'{(h-l)/2:g}' for l, h in zip(z.mn, z.mx)) + ' m' for z in zones]
    sizes = [f'{size} ({n} zones)' if n > 1 else size for size, n in Counter(dimensions).items()]
    return f'{len(zones)} base zone(s), {count} building pieces' + (
        '; ' + ', '.join(sizes) if sizes else '')


def list_altars(source):
    blocks = read_world(source)
    zones = zones_exact(source)
    name_ids = {}
    entity_containers(blocks, zones, name_ids)
    names = dict(parse_custom_strings(blocks['custom_strings'])[1]) if 'custom_strings' in blocks else {}
    for zone in zones:
        name = names.get(name_ids[zone.guid], 'Unnamed altar')
        yield f'{zone.name} | {name} | {zone.guid.hex()} | voxel bounds {zone.mn} to {zone.mx}'


def transfer(source, target, report=None, *, altar=None):
    incoming, existing = read_world(source), read_world(target)
    zones = zones_exact(source)
    require(zones, 'Source contains no altars')
    if altar is None:
        require(len(zones) == 1, 'Select a source base with --altar (use altars SOURCE to list them)')
        zone = zones[0]
    else:
        matches = [z for z in zones if altar.casefold() in (z.name.casefold(), z.guid.hex())]
        require(len(matches) == 1, f'Unknown or ambiguous source altar: {altar}')
        zone = matches[0]
    targets = zones_exact(target)
    require(zone.version == 6 and all(z.version == 6 for z in targets), 'Expected v6 base zones')
    for other in targets:
        require(zone.guid != other.guid, 'Target already contains this altar')
        separated = any(a <= b or c <= d for a, b, c, d in
                        zip(zone.mx, other.mn, other.mx, zone.mn))
        require(separated, 'Source base overlaps an existing base')
    names = [z.name for z in targets]
    require(names == [f'base{i:02d}' for i in range(len(names))], 'Unsupported base slot layout')
    new_slot = f'base{len(names):02d}'
    require(new_slot not in existing, 'Base slot already occupied')
    source_entities, _ = entity_containers(incoming, zones)
    if altar is not None:
        source_entities = select_source(incoming, source_entities, zone, [z for z in zones if z != zone], targets)
    target_entities, empty_target = entity_containers(existing, targets)
    entity_header = target_entities[0][:14]
    require(all(block[:14] == entity_header for block in target_entities + source_entities),
            'Entity block versions differ')
    combined = source_entities if empty_target else target_entities + source_entities
    require(len(combined) <= 100, 'No free two-digit entity container slot')
    blocks = {}
    for name, block in existing.items():
        if name == 'entity_chunk00':
            blocks[new_slot] = incoming[zone.name]
            for index, container in enumerate(combined):
                blocks[f'entity_chunk{index:02d}'] = container
        if name.startswith('entity_chunk'):
            continue
        if name == 'weather' and 'custom_strings' in incoming and 'custom_strings' not in existing:
            blocks['custom_strings'] = incoming['custom_strings']
        blocks[name] = block
    blocks['snapping'] = merge_pieces(incoming['snapping'], existing['snapping'])
    if not targets:
        misc = existing['miscellaneous']
        require(len(misc) == 51 and misc[35:] == bytes(16), 'Unexpected first-altar field')
        blocks['miscellaneous'] = misc[:35] + zone.guid
    if 'custom_strings' in incoming:
        if 'custom_strings' not in existing:
            blocks['custom_strings'] = incoming['custom_strings']
        else:
            head, entries = parse_custom_strings(existing['custom_strings'])
            src_head, additions = parse_custom_strings(incoming['custom_strings'])
            require(head == src_head, 'Custom string block versions differ')
            merged = dict(entries)
            for key, value in additions:
                require(merged.get(key, value) == value, 'Conflicting custom string IDs')
                merged[key] = value
            blocks['custom_strings'] = build_custom_strings(head, merged.items())
    result = encode_world(target[:48], blocks)
    require(result[12:40] == target[12:40], 'Target world identity header changed')
    previous, total, changed = verify_transfer(result, incoming, existing, zone, targets, new_slot, combined)
    if report is not None:
        report.extend([
            f'Verified {len(targets)} → {len(targets)+1} altars; {previous} → {total} building pieces.',
            f'Added {new_slot}, ID {zone.guid.hex()}, at voxel bounds {zone.mn} to {zone.mx}.',
            f'Source terrain and altar matched. Verified {len(combined)} output entity container(s).',
            'Existing bases, target world identity and saved quest knowledge matched.',
            'Added or changed sections: ' + ', '.join(changed),
        ])
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--steam-root', type=Path, default=Path.home() / '.local/share/Steam',
                        help='Steam installation directory for world discovery')
    commands = parser.add_subparsers(dest='command', required=True)
    commands.add_parser('list', help='list saved worlds and slots')
    altars = commands.add_parser('altars', help='list source altar selectors, names and bounds')
    altars.add_argument('source', help='world name, slot or file path')
    for action, help_text in [('preview', 'verify a transfer in memory'), ('copy', 'write a new world file')]:
        command = commands.add_parser(action, help=help_text)
        command.add_argument('source', help='world name, slot or file path')
        command.add_argument('target', help='world name, slot or file path')
        command.add_argument('--altar', help='copy the base at this source base slot or full altar ID')
        if action == 'copy':
            command.add_argument('output', type=Path, help='new output file')
    args = parser.parse_args()
    try:
        entries = []
        selectors = [getattr(args, key) for key in ('source', 'target') if hasattr(args, key)]
        if args.command == 'list' or any(not Path(s).expanduser().is_file() for s in selectors):
            entries = catalog(args.steam_root.expanduser().resolve())
        if args.command == 'list':
            for item in entries:
                try:
                    details = describe(item[3].read_bytes())
                except (ValueError, OSError, KeyError, IndexError, struct.error) as exc:
                    details = f'Cannot inspect base data: {exc}'
                print(label(item), '|', details)
            return
        if args.command == 'altars':
            source = resolve_world(args.source, entries).read_bytes()
            print('\n'.join(list_altars(source)) or 'No altars in source world.')
            return
        if args.command == 'copy' and args.output.exists():
            raise FileExistsError(f'Output already exists: {args.output}')
        inputs = []
        for role, selector in [('Source', args.source), ('Target', args.target)]:
            path = resolve_world(selector, entries)
            data = path.read_bytes()
            entry = next((item for item in entries if item[3] == path), None)
            title = label(entry) if entry else f'{world_name(section_block(data, "world_metadata"))} | {path}'
            print(f'{role}: {title} | {describe(data)}', flush=True)
            inputs.append(data)
        report = []
        result = transfer(*inputs, report=report, altar=args.altar)
        if args.command == 'preview':
            print('Preview verified in memory. No output written.')
        else:
            with tempfile.NamedTemporaryFile(dir=args.output.parent) as staged:
                staged.write(result)
                staged.flush()
                os.fsync(staged.fileno())
                os.link(staged.name, args.output)
            print(f'Wrote {args.output} ({len(result):,} bytes)')
        print(*report, sep='\n')
    except (ValueError, OSError, zstd.ZstdError, IndexError, KeyError, struct.error) as exc:
        parser.exit(1, f'Transfer failed: {exc}\n')


if __name__ == '__main__':
    main()
