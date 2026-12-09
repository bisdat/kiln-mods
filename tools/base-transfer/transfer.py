"""Copy one Enshrouded base to a separate world save at its original coordinates."""

import argparse
from collections import Counter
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
                raw = record.orig
                if not group['special']:
                    old = struct.unpack_from('<H', raw, 14)[0]
                    raw = raw[:14] + struct.pack('<H', indices[old]) + raw[16:]
                result.extend(raw)
    merged = entities.pack_block(head, result)
    return merged, verify_entities(merged, incoming, existing)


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


def verify_entities(block, incoming, existing):
    """Walk output bytes using the original record lengths and template identities."""
    _, raw = entities.unpack_block(block)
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
                before = record.orig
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
    return snapping.Snapping(entities.unpack_block(block)[1])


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
                metadata = entities.section_block(data, 'world_metadata')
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
    zones = ksd.zones_exact(data)
    count = sum(len(r['entries']) for r in pieces(entities.section_block(data, 'snapping')).bases)
    dimensions = [' × '.join(f'{(h-l)/2:g}' for l, h in zip(z.mn, z.mx)) + ' m' for z in zones]
    sizes = [f'{size} ({n} zones)' if n > 1 else size for size, n in Counter(dimensions).items()]
    return f'{len(zones)} base zone(s), {count} building pieces' + (
        '; ' + ', '.join(sizes) if sizes else '')


def transfer(source, target, report=None):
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
            head, entries = entities.parse_custom_strings(existing['custom_strings'])
            src_head, additions = entities.parse_custom_strings(incoming['custom_strings'])
            require(head == src_head, 'Custom string block versions differ')
            merged = dict(entries)
            for key, value in additions:
                require(merged.get(key, value) == value, 'Conflicting custom string IDs')
                merged[key] = value
            blocks['custom_strings'] = entities.build_custom_strings(head, merged.items())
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


def load_readers(directory):
    sys.path.insert(0, str(directory.resolve(strict=True)))
    global entities, ksd, snapping
    entities = importlib.import_module('entites')
    ksd = importlib.import_module('ksd_write')
    snapping = importlib.import_module('snapping')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--flameforger-tools', type=Path, required=True, metavar='DIR')
    parser.add_argument('--steam-root', type=Path, default=Path.home() / '.local/share/Steam')
    parser.add_argument('--dry-run', action='store_true', help='verify the transfer in memory')
    parser.add_argument('source', help='list, world name, Local:N, Steam:N, or file path')
    parser.add_argument('target', nargs='?')
    parser.add_argument('output', nargs='?', type=Path)
    args = parser.parse_args()
    try:
        load_readers(args.flameforger_tools)
        entries = catalog(args.steam_root.expanduser().resolve())
        if args.source == 'list' and not args.target:
            for item in entries:
                try:
                    details = describe(item[3].read_bytes())
                except (ValueError, OSError, KeyError, IndexError, struct.error) as exc:
                    details = f'Cannot inspect base data: {exc}'
                print(label(item), '|', details)
            return
        if not args.target or (not args.dry_run and not args.output):
            parser.error('provide source and target, plus a new output path unless using --dry-run')
        if not args.dry_run and args.output.exists():
            raise FileExistsError(f'Output already exists: {args.output}')
        inputs = []
        for role, selector in [('Source', args.source), ('Target', args.target)]:
            path = resolve_world(selector, entries)
            data = path.read_bytes()
            entry = next((item for item in entries if item[3] == path), None)
            title = label(entry) if entry else f'{world_name(entities.section_block(data, "world_metadata"))} | {path}'
            print(f'{role}: {title} | {describe(data)}', flush=True)
            inputs.append(data)
        report = []
        result = transfer(*inputs, report=report)
        if args.dry_run:
            print('Preview verified in memory. No output written.')
        else:
            with tempfile.NamedTemporaryFile(dir=args.output.parent) as staged:
                staged.write(result)
                staged.flush()
                os.fsync(staged.fileno())
                os.link(staged.name, args.output)
            print(f'Wrote {args.output} ({len(result):,} bytes)')
        print(*report, sep='\n')
    except (ValueError, OSError, ImportError, IndexError, KeyError, struct.error) as exc:
        parser.exit(1, f'Transfer failed: {exc}\n')


if __name__ == '__main__':
    main()
