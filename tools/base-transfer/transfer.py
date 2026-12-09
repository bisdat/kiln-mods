"""Copy one Enshrouded base to a separate world save at its original coordinates."""

import argparse
import bisect
from collections import Counter, deque
import math
from compression import zstd
from dataclasses import dataclass
import os
from pathlib import Path
import struct
import sys
import tempfile


# Entity boundary parsing and XXH3 routines adapted from release 1.0.0,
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
            zones.append(Zone(name, data[offset + 14:offset + 30], low, high, data[offset + 58]))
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


POSITION_UNITS_PER_METRE = 16384
SECTION_ORDER_14 = [bytes.fromhex(value) for value in (
    'cf6194c0 7d6b8b34 18473db2 adef0770 30c9f486 2b21dfb0 67b265b2 '
    'c440638f 91d9f3d9 e9c572de e8562fd9 b05635d6 3268c58d 18a91d40').split()]


def get_local(rec):
    v = struct.unpack_from('<Q', rec, 0)[0]
    return ((v & 0x1FFFFF) / POSITION_UNITS_PER_METRE, ((v >> 21) & 0x1FFFFF) / POSITION_UNITS_PER_METRE, (v >> 42) / POSITION_UNITS_PER_METRE)


class EntityChunk:
    """Find group and record boundaries in the game's 14-section entity container."""
    def __init__(self, raw):
        self.raw = raw
        self.nt = struct.unpack_from('<H', raw, 0)[0]
        self.templates = [raw[2 + 16 * k:18 + 16 * k] for k in range(self.nt)]
        self.p0 = 2 + 16 * self.nt
        self.nsec = raw[self.p0]
        require(self.nsec == len(SECTION_ORDER_14), 'Expected 14 entity sections')
        self.order = SECTION_ORDER_14
        self.sections = self._parse()
        self.groups = [g for sec in self.sections for g in sec['groups']]

    def _is_rec(self, offset, special=False):
        if offset + 17 > len(self.raw):
            return False
        scale, template = struct.unpack_from('<HH', self.raw, offset + 12)
        if special:
            return 0x1C00 <= scale <= 0x2400 and not self.raw[offset + 7] & 0x80
        return 0x0400 <= scale <= 0x4000 and template < self.nt

    def _parse(self):
        d, end = self.raw, len(self.raw)
        MAXLEN = 4096
        heads, pos = [], self.p0 + 1
        for k, hsh in enumerate(self.order):
            h = d.find(hsh, pos) if k else pos
            if h < 0 or (k == 0 and d[h:h + 4] != hsh):
                raise ValueError(f'Missing entity section {hsh.hex()}')
            heads.append((h, struct.unpack_from('<H', d, h + 4)[0]))
            pos = h + 6
        # Records have no length field. Identify candidate starts, then partition each group.
        rec_ok = [o for o in range(self.p0, end - 17 + 1) if self._is_rec(o)]
        base_cells = [tuple(d[heads[0][0] + 6:heads[0][0] + 9])]
        if not heads[0][1]:
            base_cells = [(0, 0, 0)]

        def between(lst, lo, hi):
            return lst[bisect.bisect_left(lst, lo):bisect.bisect_right(lst, hi)]

        out = []
        for si, (h, ng) in enumerate(heads):
            r0 = h + 6
            r1 = heads[si + 1][0] if si + 1 < len(heads) else end
            special = si == 0
            fixed16 = d[h:h + 4] == self.order[-1]
            sec = {'hash': d[h:h + 4], 'groups': []}
            if ng == 0:
                if r0 != r1:
                    raise ValueError(f'Empty entity section {sec["hash"].hex()} has {r1 - r0} trailing bytes')
                out.append(sec)
                continue
            memo = {}
            # Objects occur within 16 cells of an altar; the altar section itself has no such bound.
            hdr = [o for o in range(r0, r1 - 22)
                   if 1 <= struct.unpack_from('<I', d, o + 3)[0] <= (r1 - o - 7) // 17
                   and (special or any(all(abs(d[o + k] - c[k]) <= 16 for k in range(3)) for c in base_cells))]

            def group_at(pos, left):
                if left == 0:
                    return [] if pos == r1 else None
                key = ('g', pos, left)
                if key in memo:
                    return memo[key]
                memo[key] = None
                if pos + 7 > r1:
                    return None
                n = struct.unpack_from('<I', d, pos + 3)[0]
                if not 1 <= n <= (r1 - pos - 7) // 17 or (special and n > 8):
                    return None
                res = recs_at(pos + 7, n, left)
                if res is not None:
                    memo[key] = [(pos, n)] + res
                return memo[key]

            def recs_at(pos, n, left):
                key = ('r', pos, n, left)
                if key in memo:
                    return memo[key]
                memo[key] = None
                if 17 * n > r1 - pos or not self._is_rec(pos, special):
                    return None
                hi = pos + 17 if (fixed16 and d[pos + 16] == 0) else min(r1, pos + MAXLEN)
                if n > 1:
                    cands = range(pos + 17, hi + 1) if special else between(rec_ok, pos + 17, hi)
                elif left > 1:
                    cands = between(hdr, pos + 17, hi)
                else:
                    cands = [r1] if r1 <= hi else []
                for q in cands:
                    sub = recs_at(q, n - 1, left) if n > 1 else group_at(q, left - 1)
                    if sub is not None:
                        memo[key] = sub
                        break
                return memo[key]

            group_offsets = group_at(r0, ng)
            if group_offsets is None:
                raise ValueError(f'Cannot decode groups in entity section {sec["hash"].hex()}')
            for gi, (o, n) in enumerate(group_offsets):
                nxt = group_offsets[gi + 1][0] if gi + 1 < len(group_offsets) else r1
                starts = self._base_split(o + 7, nxt, n) if special else self._best_split(o + 7, nxt, n, rec_ok, fixed16)
                if starts is None:
                    raise ValueError(f'Cannot decode records in group at offset {o}')
                bounds = starts + [nxt]
                sec['groups'].append({'off': o, 'cell': tuple(d[o:o + 3]), 'special': special,
                                      'records': [d[a:b] for a, b in zip(bounds, bounds[1:])]})
            out.append(sec)
            if special and sec['groups']:
                base_cells = [g['cell'] for g in sec['groups']]
        return out

    def _base_split(self, s, e, n):
        if n == 1:
            return [s]
        raise ValueError('Multiple altars in the same cell are unsupported')

    def _score(self, o, med=None):
        d = self.raw
        v = struct.unpack_from('<Q', d, o)[0]
        sc = 0
        if med is not None:
            xm, ym, zm = med
            dy = abs(((v >> 21) & 0x1FFFFF) / POSITION_UNITS_PER_METRE - ym)
            sc += max(-40.0, 8 - 2 * dy)
            dh = math.hypot((v & 0x1FFFFF) / POSITION_UNITS_PER_METRE - xm, (v >> 42) / POSITION_UNITS_PER_METRE - zm)
            sc -= min(40.0, max(0.0, dh - 32) * 0.5)
        f = (v & 0x1FFFFF, (v >> 21) & 0x1FFFFF, v >> 42)
        if min(f) < 64:
            sc -= 8
        sc -= 10 * sum(1 for t in (f[0], f[2]) if t < 0.25 * POSITION_UNITS_PER_METRE)
        scale = struct.unpack_from('<H', d, o + 12)[0]
        if (scale >> 6) & 0x80:
            sc += 4
        if not 0x0C00 <= scale <= 0x3400:
            sc -= 30
        if not v >> 63:
            sc += 2
        if not v & 3:
            sc += 1
        return sc

    def _best_split(self, s, e, n, rec_ok, fixed16=False):
        """Score viable partitions twice, using the first pass to estimate group position."""
        first = self._split_dp(s, e, n, rec_ok, None, fixed16)
        if not first:
            return None
        loc = [get_local(self.raw[o:o + 8]) for o in first]
        med = tuple(sorted(c[k] for c in loc)[len(loc) // 2] for k in range(3))
        return self._split_dp(s, e, n, rec_ok, med, fixed16) or first

    def _split_dp(self, s, e, n, rec_ok, med, fixed16=False):
        """Find the highest-scoring sequence of record starts with a sliding maximum."""
        d = self.raw
        i0, i1 = bisect.bisect_left(rec_ok, s), bisect.bisect_left(rec_ok, e)
        cand = rec_ok[i0:i1]
        if not cand or cand[0] != s:
            return None
        NEG = float('-inf')
        m = len(cand)
        pos = cand + [e]
        idx = {o: j for j, o in enumerate(pos)}
        sc = [self._score(o, med) for o in cand]
        zero = [d[o + 16] == 0 for o in cand]
        exact16 = [idx.get(o + 17) for o in cand]
        only16 = [fixed16 and z for z in zero]
        prev = [NEG] * (m + 1)
        prev[m] = 0
        nxt = []
        for k in range(1, n + 1):
            cur = [NEG] * (m + 1)
            nk = [None] * (m + 1)
            dq = deque()
            add = m
            for j in range(m - 1, -1, -1):
                o = pos[j]
                lo, hi = o + 17, o + 2048
                while add > j and pos[add] >= lo:
                    v = prev[add]
                    if v > NEG:
                        while dq and prev[dq[-1]] <= v:
                            dq.pop()
                        dq.append(add)
                    add -= 1
                while dq and pos[dq[0]] > hi:
                    dq.popleft()
                ex = exact16[j]
                if only16[j]:
                    if ex is not None and prev[ex] > NEG:
                        cur[j], nk[j] = sc[j] + prev[ex], ex
                    continue
                if not dq:
                    continue
                best_i = dq[0]
                if zero[j]:
                    w = prev[best_i] - (0 if best_i == ex else 3)
                    if ex is not None and prev[ex] > NEG and prev[ex] >= w:
                        cur[j], nk[j] = sc[j] + prev[ex], ex
                    else:
                        cur[j], nk[j] = sc[j] + w, best_i
                else:
                    cur[j], nk[j] = sc[j] + prev[best_i], best_i
            nxt.append(nk)
            prev = cur
        if prev[0] == NEG:
            return None
        out, j = [], 0
        for k in range(n, 0, -1):
            out.append(pos[j])
            j = nxt[k - 1][j]
        return out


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
    require(not any(n.startswith('entity_chunk') and n != 'entity_chunk00' for n in blocks),
            'Multiple entity containers are unsupported')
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


def merge_entities(source, target, source_zone, target_zones):
    source_head, source_raw = unpack_block(source)
    head, target_raw = unpack_block(target)
    require(head == source_head, 'Entity block versions differ')
    incoming = EntityChunk(source_raw)
    existing = EntityChunk(target_raw)
    require(incoming.order == existing.order,
            'Expected matching 14-section entity containers')
    for container, zones in ((incoming, [source_zone]), (existing, target_zones)):
        altars = [r[14:30] for g in container.sections[0]['groups'] for r in g['records']]
        require(sorted(altars) == sorted(z.guid for z in zones), 'Altar IDs and terrain zones disagree')
    if not existing.groups:
        return source, verify_entities(source, incoming, existing)

    templates = list(existing.templates)
    for template in incoming.templates:
        if template not in templates:
            templates.append(template)
    indices = [templates.index(t) for t in incoming.templates]
    result = bytearray(struct.pack('<H', len(templates)) + b''.join(templates) + bytes([existing.nsec]))
    cursor = existing.p0 + 1
    for i, section in enumerate(incoming.sections):
        signature = section['hash']
        require(target_raw[cursor:cursor + 4] == signature, 'Unexpected entity section order')
        end = len(target_raw)
        if i + 1 < incoming.nsec:
            following = incoming.order[i + 1]
            require(target_raw.count(following, cursor + 6) == 1, 'Ambiguous entity section boundary')
            end = target_raw.index(following, cursor + 6)
        groups = section['groups']
        count = struct.unpack_from('<H', target_raw, cursor + 4)[0]
        result.extend(signature + struct.pack('<H', count + len(groups)))
        # Preserve existing records exactly, including fields unknown to the parser.
        result.extend(target_raw[cursor + 6:end])
        cursor = end
        for group in groups:
            result.extend(bytes(group['cell']) + struct.pack('<I', len(group['records'])))
            for record in group['records']:
                raw = record
                if not group['special']:
                    old = struct.unpack_from('<H', raw, 14)[0]
                    raw = raw[:14] + struct.pack('<H', indices[old]) + raw[16:]
                result.extend(raw)
    merged = pack_block(head, result)
    return merged, verify_entities(merged, incoming, existing)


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


def verify_entities(block, incoming, existing):
    """Walk output bytes using the original record lengths and template identities."""
    _, raw = unpack_block(block)
    count = struct.unpack_from('<H', raw)[0]
    templates = [raw[2 + i * 16:18 + i * 16] for i in range(count)]
    cursor = 2 + 16 * count
    require(raw[cursor] == incoming.nsec, 'Output entity section count differs')
    cursor += 1
    checked = 0
    for i, signature in enumerate(incoming.order):
        groups = [(container, group) for container in (existing, incoming)
                  for group in container.sections[i]['groups']]
        require(raw[cursor:cursor + 6] == signature + struct.pack('<H', len(groups)),
                'Output entity section or group count differs')
        cursor += 6
        for container, group in groups:
            header = bytes(group['cell']) + struct.pack('<I', len(group['records']))
            require(raw[cursor:cursor + 7] == header, 'Output entity cell or record count differs')
            cursor += 7
            for record in group['records']:
                before = record
                after = raw[cursor:cursor + len(before)]
                cursor += len(before)
                if group['special'] or container is existing:
                    require(after == before, 'Existing entity or altar changed')
                else:
                    old = struct.unpack_from('<H', before, 14)[0]
                    new = struct.unpack_from('<H', after, 14)[0]
                    require(before[:14] == after[:14] and before[16:] == after[16:] and
                            new < count and templates[new] == container.templates[old],
                            'Transferred entity data or template identity changed')
                    checked += 1
    require(cursor == len(raw), 'Unexpected trailing entity bytes')
    if existing.groups:
        require(templates[:existing.nt] == existing.templates, 'Existing template identities changed')
    return checked


def pieces(block):
    return Snapping(unpack_block(block)[1])


def verify_transfer(result, incoming, existing, zone, targets, new_slot):
    output = read_world(result)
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


def transfer(source, target, report=None):
    incoming, existing = read_world(source), read_world(target)
    zones = zones_exact(source)
    require(len(zones) == 1, 'Source must contain exactly one altar/base')
    zone = zones[0]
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
    blocks = {}
    for name, block in existing.items():
        if name == 'entity_chunk00':
            blocks[new_slot] = incoming[zone.name]
        if name == 'weather' and 'custom_strings' in incoming and 'custom_strings' not in existing:
            blocks['custom_strings'] = incoming['custom_strings']
        blocks[name] = block
    blocks['entity_chunk00'], checked = merge_entities(
        incoming['entity_chunk00'], existing['entity_chunk00'], zone, targets)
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
    previous, total, changed = verify_transfer(result, incoming, existing, zone, targets, new_slot)
    if report is not None:
        report.extend([
            f'Verified {len(targets)} → {len(targets)+1} altars; {previous} → {total} building pieces.',
            f'Added {new_slot}, ID {zone.guid.hex()}, at voxel bounds {zone.mn} to {zone.mx}.',
            f'Source terrain and altar matched; {checked} non-altar entity template IDs verified.',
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
    for action, help_text in [('preview', 'verify a transfer in memory'), ('copy', 'write a new world file')]:
        command = commands.add_parser(action, help=help_text)
        command.add_argument('source', help='world name, slot or file path')
        command.add_argument('target', help='world name, slot or file path')
        if action == 'copy':
            command.add_argument('output', type=Path, help='new output file')
    args = parser.parse_args()
    sys.setrecursionlimit(max(sys.getrecursionlimit(), 20000))
    try:
        entries = []
        if args.command == 'list' or not all(Path(value).expanduser().is_file()
                                             for value in (args.source, args.target)):
            entries = catalog(args.steam_root.expanduser().resolve())
        if args.command == 'list':
            for item in entries:
                try:
                    details = describe(item[3].read_bytes())
                except (ValueError, OSError, KeyError, IndexError, struct.error) as exc:
                    details = f'Cannot inspect base data: {exc}'
                print(label(item), '|', details)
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
        result = transfer(*inputs, report=report)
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
