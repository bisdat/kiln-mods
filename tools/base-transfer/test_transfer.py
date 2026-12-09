"""Offline regression tests for the single-file transfer CLI."""
import hashlib
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest

import transfer as tool


def block_header(kind, version):
    return b'S2BH' + struct.pack('<IBBI', 2, kind, 0, version)


def fixture(name, base_id=0, origin=0):
    """Minimal synthetic SV2C with an optional altar, decor entity and building piece."""
    name_bytes = name.encode()
    metadata = block_header(11, 3) + bytes(57) + struct.pack('<I', len(name_bytes)) + name_bytes
    blocks = {'world_metadata': metadata}
    guid = bytes([base_id]) * 16
    if base_id:
        terrain = bytes([6]) + bytes(4096)
        blocks['base00'] = (block_header(2, 2) + guid +
                            struct.pack('<6iI', origin, 0, 0, origin + 32, 32, 32, len(terrain)) + terrain)
    types = list(tool.SECTION_ORDER_14)
    raw = bytearray(struct.pack('<H', bool(base_id)))
    if base_id:
        raw.extend(bytes([base_id + 40]) * 16)
    raw.append(len(types))
    for i, signature in enumerate(types):
        populated = bool(base_id and i in (0, len(types) - 1))
        raw.extend(signature + struct.pack('<H', populated))
        if populated:
            raw.extend(bytes([base_id, 3, 4]) + struct.pack('<I', 1))
            raw.extend(bytes(12) + struct.pack('<H', 0x2000))
            raw.extend(guid + bytes(9) if i == 0 else bytes(3))
    blocks['entity_chunk00'] = tool.pack_block(block_header(3, 24), raw)
    pieces = b'SBV2' + struct.pack('<H', bool(base_id))
    if base_id:
        pieces += struct.pack('<HHI', base_id, 0, 1) + bytes([base_id]) * 20
    blocks['snapping'] = tool.pack_block(block_header(5, 1), pieces)
    blocks['miscellaneous'] = block_header(1, 3) + bytes(21) + guid
    blocks['world_knowledge'] = block_header(9, 1) + name_bytes
    return tool.encode_world(b'SV2C' + bytes(44), blocks)


class TransferTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.empty = fixture('New')
        cls.first = fixture('First', 1)
        cls.second = fixture('Second', 2, 256)

    def test_xxh3_reference_vectors(self):
        vectors = {0: 0x2d06800538d394c2, 8: 0x3a1c2d7c85af88f8, 16: 0x8355e3a6f61770db,
                   128: 0x85c6174c7ff4c46b, 129: 0xec7642b431ba3e5a, 240: 0x375a384d957fe865,
                   241: 0x02e8cd95421c6d02, 1025: 0xe95c42288f28186e}
        for size, expected in vectors.items():
            with self.subTest(size=size):
                self.assertEqual(tool.xxh3_64(bytes(i % 251 for i in range(size))), expected)

    def test_first_base_preserves_container_and_knowledge(self):
        output = tool.read_world(tool.transfer(self.first, self.empty))
        self.assertEqual(output['entity_chunk00'], tool.read_world(self.first)['entity_chunk00'])
        self.assertEqual(output['world_knowledge'], tool.read_world(self.empty)['world_knowledge'])

    def test_cristal_oscuro_added_to_resaved_two_base_test(self):
        # Model a game resave: both existing altars are in chunk00. The incoming
        # container uses its own template zero and carries variable-length records.
        target = tool.transfer(self.second, self.first)
        blocks = tool.read_world(target)
        head, raw = tool.unpack_block(blocks['entity_chunk00'])
        cursor = raw.index(tool.SECTION_ORDER_14[0]) + 4
        second_raw = tool.unpack_block(blocks.pop('entity_chunk01'))[1]
        group_start = second_raw.index(tool.SECTION_ORDER_14[0]) + 6
        group_end = second_raw.index(tool.SECTION_ORDER_14[1], group_start)
        end = raw.index(tool.SECTION_ORDER_14[1], cursor)
        consolidated = (raw[:cursor] + struct.pack('<H', 2) + raw[cursor+2:end]
                        + second_raw[group_start:group_end] + raw[end:])
        blocks['entity_chunk00'] = tool.pack_block(head, consolidated)
        target = tool.encode_world(target[:48], blocks)
        source = fixture('Cristal Oscuro', 3, 512)
        incoming = tool.read_world(source)
        head, raw = tool.unpack_block(incoming['entity_chunk00'])
        incoming['entity_chunk00'] = tool.pack_block(head, raw[:-1] + bytes.fromhex('0102030405'))
        source = tool.encode_world(source[:48], incoming)

        report = []
        result = tool.read_world(tool.transfer(source, target, report))
        self.assertEqual(result['entity_chunk00'], blocks['entity_chunk00'])
        self.assertEqual(result['entity_chunk01'], incoming['entity_chunk00'])
        self.assertEqual(result['base02'], incoming['base00'])
        for name in ('base00', 'base01', 'world_metadata', 'world_knowledge'):
            self.assertEqual(result[name], blocks[name])
        self.assertIn('2 → 3 altars', report[0])
        self.assertIn('2 → 3 building pieces', report[0])

    @unittest.skipUnless(os.environ.get('CRISTAL_REPLAY_DIR'), 'requires private pre-transfer snapshots')
    def test_accepted_cristal_save_digest(self):
        folder = Path(os.environ['CRISTAL_REPLAY_DIR'])
        source = (folder / 'world3.ksd').read_bytes()
        target = (folder / 'world8.before.ksd').read_bytes()
        self.assertEqual(hashlib.sha256(source).hexdigest(),
                         '3169361f4ecf04c2002be93bdc4ee2eadebc4d2e83faf0fc4bb5aedb581f1ba4')
        self.assertEqual(hashlib.sha256(target).hexdigest(),
                         'f253c1fa314767e31d6f7cf623159b7b8d9d1e8e1f7724d05b3fbe7a4e56a6f6')
        result = tool.transfer(source, target)
        self.assertEqual(hashlib.sha256(result).hexdigest(),
                         'daabdaebc2487cf36241883f87ae8d6d87f02b9bc08528b18e35c2d3c93aee11')

    @unittest.skipUnless(os.environ.get('CRISTAL_REPLAY_DIR'), 'requires private pre-transfer snapshots')
    def test_select_manoir_from_resaved_two_altar_world(self):
        folder = Path(os.environ['CRISTAL_REPLAY_DIR'])
        source = (folder / 'world8.before.ksd').read_bytes()
        target = (folder / 'world3.ksd').read_bytes()
        result = tool.transfer(source, target, altar='77286987743148759a5a6addc21e8d19')
        blocks = tool.read_world(result)
        self.assertEqual(blocks['base00'], tool.section_block(target, 'base00'))
        self.assertEqual(blocks['base01'], tool.section_block(source, 'base01'))
        self.assertEqual(len(tool.zones_exact(result)), 2)
        previous = tool.pieces(tool.section_block(target, 'snapping')).bases
        added = tool.pieces(blocks['snapping']).bases[len(previous):]
        self.assertEqual(sum(len(r['entries']) for r in added), 2314)
        raw = tool.unpack_block(blocks['entity_chunk01'])[1]
        filtered, count, _ = tool.EntityReader(raw).select(tool.zones_exact(result)[1])
        self.assertEqual(filtered, raw)
        self.assertEqual(count, 488)

    def test_append_before_game_consolidation(self):
        target = tool.transfer(self.second, self.first)
        before = tool.read_world(target)
        source = fixture('Third', 3, 512)
        result = tool.read_world(tool.transfer(source, target))
        for name in ('entity_chunk00', 'entity_chunk01'):
            self.assertEqual(result[name], before[name])
        self.assertEqual(result['entity_chunk02'], tool.read_world(source)['entity_chunk00'])

    def test_rejects_unmatched_altar(self):
        blocks = tool.read_world(self.first)
        blocks['entity_chunk00'] = tool.read_world(self.second)['entity_chunk00']
        with self.assertRaisesRegex(ValueError, 'Altar IDs'):
            tool.transfer(tool.encode_world(self.first[:48], blocks), self.empty)

    def test_duplicate_and_overlap(self):
        with self.assertRaisesRegex(ValueError, 'already contains'):
            tool.transfer(self.first, self.first)
        with self.assertRaisesRegex(ValueError, 'overlaps'):
            tool.transfer(fixture('Nearby', 3, 10), self.first)

    def test_select_second_altar_in_shared_entity_cell_and_piece_region(self):
        # Two altars in one game-written group. A chest in the second base has
        # an inventory item whose bytes include a section signature.
        blocks = tool.read_world(self.first)
        terrain = tool.read_world(fixture('Other', 2, 64))['base00']
        blocks['base01'] = terrain
        first_guid, second_guid = blocks['base00'][14:30], terrain[14:30]
        first_key, second_key = 0x1234567890123456, 0x7812345609876543
        chest_key = 0x1122334455667788

        def entity(x, body):
            return struct.pack('<QIH', x * 8192, 0, 0x2000) + body

        first_altar = entity(3, first_guid + bytes(1) + struct.pack('<Q', first_key))
        second_altar = entity(68, second_guid + bytes(1) + struct.pack('<Q', second_key))
        item = bytes(1) + tool.SECTION_ORDER_14[6] + bytes([2, 0, 0])
        chest = entity(64, struct.pack('<HBQBB', 1, 8, chest_key, 0, 1) + item)
        outside = entity(96, struct.pack('<HB', 0, 0))
        decor = entity(95, struct.pack('<HBI', 1, 1, 27))
        first_decor = entity(7, struct.pack('<HB', 0, 0))
        templates = struct.pack('<H', 2) + b'A' * 16 + b'B' * 16 + bytes([14])

        def container(groups):
            raw = bytearray(templates)
            for i, signature in enumerate(tool.SECTION_ORDER_14):
                records = groups.get(i, [])
                raw.extend(signature + struct.pack('<H', bool(records)))
                if records:
                    raw.extend(bytes(3) + struct.pack('<I', len(records)) + b''.join(records))
            return tool.pack_block(block_header(3, 24), raw)

        blocks['entity_chunk00'] = container({0: [first_altar, second_altar], 2: [chest],
                                               13: [outside, decor, first_decor]})
        names = [(first_key, 'First'), (second_key, 'Second'), (chest_key, 'Supplies')]
        blocks['custom_strings'] = tool.build_custom_strings(block_header(4, 1), names)
        piece = bytearray(20)
        piece[12:15] = bytes([4, 1, 1])
        piece[10] = 2
        first_piece = bytes(piece)
        piece[10] = 63  # crosses the selected base's minimum X
        second_piece = bytes(piece)
        snap = b'SBV2' + struct.pack('<HHHI', 1, 0, 0, 2) + first_piece + second_piece
        blocks['snapping'] = tool.pack_block(block_header(5, 1), snap)
        source = tool.encode_world(self.first[:48], blocks)
        target = fixture('TEST', 3, 512)
        expected = container({0: [second_altar], 2: [chest], 13: [decor]})
        self.assertIn('base01 | Second | ' + second_guid.hex(), '\n'.join(tool.list_altars(source)))
        with self.assertRaisesRegex(ValueError, 'Select a source base'):
            tool.transfer(source, target)
        with self.assertRaisesRegex(ValueError, 'Unknown or ambiguous'):
            tool.transfer(source, target, altar='base02')
        for selector in ('base01', second_guid.hex()):
            result = tool.read_world(tool.transfer(source, target, altar=selector))
            self.assertEqual(result['entity_chunk01'], expected)
            self.assertEqual(result['base01'], terrain)
            existing = tool.read_world(target)
            for name in ('base00', 'entity_chunk00', 'world_knowledge', 'world_metadata'):
                self.assertEqual(result[name], existing[name])
            self.assertEqual(tool.pieces(result['snapping']).bases,
                             tool.pieces(existing['snapping']).bases +
                             [{'ox': 0, 'oz': 0, 'entries': [second_piece]}])
            self.assertEqual(tool.parse_custom_strings(result['custom_strings'])[1], names[1:])

        # The selected piece protrudes one voxel into a target ending at X=64.
        with self.assertRaisesRegex(ValueError, 'extends into an existing target base'):
            tool.transfer(source, fixture('Adjacent', 3, 32), altar='base01')

        # Unsupported component flags must fail before publishing a candidate.
        blocks['entity_chunk00'] = container({0: [first_altar, second_altar],
                                               13: [entity(70, struct.pack('<HB', 1, 128))]})
        with self.assertRaisesRegex(ValueError, 'Unsupported entity field mask'):
            tool.transfer(tool.encode_world(source[:48], blocks), target, altar='base01')

    def test_discovery_and_preview(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            local = root / 'steamapps/compatdata/1203620/pfx/drive_c/users/steamuser/Saved Games/keen games/Enshrouded/default'
            steam = root / 'userdata/123/1203620/remote'
            local.mkdir(parents=True)
            steam.mkdir(parents=True)
            (local / 'world0.ksd').write_bytes(self.empty)
            (steam / 'world2.ksd').write_bytes(self.empty)
            (local / 'world1.ksd').write_bytes(self.first)
            standalone = root / 'transfer.py'
            standalone.write_bytes(Path(tool.__file__).read_bytes())

            def run(*args):
                return subprocess.run([sys.executable, '-I', '-S', standalone, '--steam-root', root, *args],
                                      capture_output=True, text=True)
            altars = run('altars', 'First')
            self.assertEqual(altars.returncode, 0, altars.stderr)
            self.assertIn('base00', altars.stdout)
            listing = run('list')
            self.assertEqual(listing.returncode, 0, listing.stderr)
            self.assertIn('New | Steam slot 3', listing.stdout)
            self.assertIn('Ambiguous world', run('preview', 'First', 'New').stderr)
            output = root / 'candidate.ksd'
            preview = run('preview', 'First', 'Local:1')
            self.assertEqual(preview.returncode, 0, preview.stderr)
            self.assertIn('0 → 1 altars', preview.stdout)
            self.assertFalse(output.exists())
            copied = run('copy', 'First', 'Local:1', output, '--altar', 'base00')
            self.assertEqual(copied.returncode, 0, copied.stderr)
            self.assertIn('base00', tool.read_world(output.read_bytes()))
            output.write_bytes(b'keep')
            self.assertNotEqual(run('copy', 'First', 'Local:1', output).returncode, 0)
            self.assertEqual(output.read_bytes(), b'keep')


if __name__ == '__main__':
    unittest.main()
