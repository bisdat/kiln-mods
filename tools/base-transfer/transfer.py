"""Copy one Enshrouded base to a separate world save at its original coordinates."""

import argparse
import importlib
import os
from pathlib import Path
import struct
import sys
import tempfile


def require(condition, message):
    if not condition:
        raise ValueError(message)


def read_world(data):
    require(data.startswith(b'SV2C') and len(data) == struct.unpack_from('<I', data, 8)[0],
            'Invalid SV2C save header or file length')
    blocks = {}
    for name, offset, size, checksum in ksd.sections(data):
        block = data[offset:offset + size]
        require(name not in blocks and len(block) == size and block.startswith(b'S2BH'),
                f'Invalid or duplicate section: {name}')
        require(ksd.xxh3_64(block) & 0xffffffff == checksum, f'Checksum mismatch: {name}')
        blocks[name] = block
    require('world_metadata' in blocks, 'Expected a world save')
    require(not any(n.startswith('entity_chunk') and n != 'entity_chunk00' for n in blocks),
            'Multiple entity containers are unsupported')
    return blocks


def encode_world(header, blocks):
    result = bytearray(header)
    entries = []
    for name, block in blocks.items():
        entries.append((name.encode(), len(result), len(block), ksd.xxh3_64(block) & 0xffffffff))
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
    source_head, source_raw = entities.unpack_block(source)
    head, target_raw = entities.unpack_block(target)
    require(head == source_head, 'Entity block versions differ')
    incoming = entities.EntityChunk(source_raw)
    existing = entities.EntityChunk(target_raw)
    require(incoming.new and existing.new and incoming.order == existing.order,
            'Expected matching 14-section entity containers')
    for container, zones in ((incoming, [source_zone]), (existing, target_zones)):
        altars = [r.orig[14:30] for g in container.sections[0]['groups'] for r in g['records']]
        require(sorted(altars) == sorted(z.guid for z in zones), 'Altar IDs and terrain zones disagree')
    if not existing.groups:
        return source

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
                raw = record.orig
                if not group['special']:
                    old = struct.unpack_from('<H', raw, 14)[0]
                    raw = raw[:14] + struct.pack('<H', indices[old]) + raw[16:]
                result.extend(raw)
    return entities.pack_block(head, result)


def merge_pieces(source, target):
    head, raw = entities.unpack_block(target)
    src_head, src_raw = entities.unpack_block(source)
    require(head == src_head, 'Snapping block versions differ')
    existing = snapping.Snapping(raw)
    incoming = snapping.Snapping(src_raw)
    regions = {(b['ox'], b['oz']) for b in existing.bases}
    require(all((b['ox'], b['oz']) not in regions for b in incoming.bases),
            'Source and target share a snapping region')
    if not existing.bases:
        return source
    existing.bases.extend(incoming.bases)
    return entities.pack_block(head, existing.serialize())


def transfer(source, target):
    incoming, existing = read_world(source), read_world(target)
    zones = ksd.zones_exact(source)
    require(len(zones) == 1, 'Source must contain exactly one altar/base')
    zone = zones[0]
    targets = ksd.zones_exact(target)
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
    blocks['entity_chunk00'] = merge_entities(incoming['entity_chunk00'], existing['entity_chunk00'],
                                              zone, targets)
    blocks['snapping'] = merge_pieces(incoming['snapping'], existing['snapping'])
    if not targets:
        misc = existing['miscellaneous']
        require(len(misc) == 51 and misc[35:] == bytes(16), 'Unexpected first-altar field')
        blocks['miscellaneous'] = misc[:35] + zone.guid
    if 'custom_strings' in incoming:
        if 'custom_strings' not in existing:
            blocks['custom_strings'] = incoming['custom_strings']
        else:
            head, entries = entities.parse_custom_strings(existing['custom_strings'])
            src_head, additions = entities.parse_custom_strings(incoming['custom_strings'])
            require(head == src_head, 'Custom string block versions differ')
            merged = dict(entries)
            for key, value in additions:
                require(merged.get(key, value) == value, 'Conflicting custom string IDs')
                merged[key] = value
            blocks['custom_strings'] = entities.build_custom_strings(head, merged.items())
    return encode_world(target[:48], blocks)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--flameforger-tools', type=Path, required=True, metavar='DIR',
                        help='tools directory of the local Flameforger checkout')
    parser.add_argument('source', type=Path)
    parser.add_argument('target', type=Path)
    parser.add_argument('output', type=Path, help='new .ksd file')
    args = parser.parse_args()
    try:
        if args.output.exists():
            raise FileExistsError(f'Output already exists: {args.output}')
        sys.path.insert(0, str(args.flameforger_tools.resolve(strict=True)))
        global entities, ksd, snapping
        entities = importlib.import_module('entites')
        ksd = importlib.import_module('ksd_write')
        snapping = importlib.import_module('snapping')
        result = transfer(args.source.read_bytes(), args.target.read_bytes())
        # Publish only a complete file. A concurrent invocation cannot overwrite it.
        with tempfile.NamedTemporaryFile(dir=args.output.parent) as staged:
            staged.write(result)
            staged.flush()
            os.fsync(staged.fileno())
            os.link(staged.name, args.output)
    except (ValueError, OSError, ImportError, IndexError, KeyError, struct.error) as exc:
        parser.exit(1, f'Transfer failed: {exc}\n')
    print(f'Wrote {args.output} ({len(result):,} bytes)')


if __name__ == '__main__':
    main()
