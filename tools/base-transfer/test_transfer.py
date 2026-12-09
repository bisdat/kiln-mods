"""Run with FLAMEFORGER_TOOLS pointing to the tested reader checkout."""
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
    types = list(tool.entities.SECTION_ORDER_14)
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
    blocks['entity_chunk00'] = tool.entities.pack_block(block_header(3, 24), raw)
    pieces = b'SBV2' + struct.pack('<H', bool(base_id))
    if base_id:
        pieces += struct.pack('<HHI', base_id, 0, 1) + bytes([base_id]) * 20
    blocks['snapping'] = tool.entities.pack_block(block_header(5, 1), pieces)
    blocks['miscellaneous'] = block_header(1, 3) + bytes(21) + guid
    blocks['world_knowledge'] = block_header(9, 1) + name_bytes
    return tool.encode_world(b'SV2C' + bytes(44), blocks)


class TransferTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.readers = Path(os.environ['FLAMEFORGER_TOOLS']).resolve()
        tool.load_readers(cls.readers)
        cls.empty = fixture('New')
        cls.first = fixture('First', 1)
        cls.second = fixture('Second', 2, 256)

    def test_first_base_preserves_container_and_knowledge(self):
        output = tool.read_world(tool.transfer(self.first, self.empty))
        self.assertEqual(output['entity_chunk00'], tool.read_world(self.first)['entity_chunk00'])
        self.assertEqual(output['world_knowledge'], tool.read_world(self.empty)['world_knowledge'])

    def test_addition_preserves_bases_and_resolves_template(self):
        report = []
        output = tool.read_world(tool.transfer(self.second, self.first, report))
        self.assertEqual(output['base00'], tool.read_world(self.first)['base00'])
        self.assertEqual(output['base01'], tool.read_world(self.second)['base00'])
        chunk = tool.entities.EntityChunk(tool.entities.unpack_block(output['entity_chunk00'])[1])
        record = chunk.sections[-1]['groups'][-1]['records'][0]
        self.assertEqual(chunk.templates[tool.entities.template_index(record)], bytes([42]) * 16)
        self.assertIn('1 → 2 building pieces', report[0])

    def test_rejects_wrong_remapped_identity(self):
        def chunk(data):
            block = tool.read_world(data)['entity_chunk00']
            return tool.entities.EntityChunk(tool.entities.unpack_block(block)[1])

        merged = tool.read_world(tool.transfer(self.second, self.first))['entity_chunk00']
        head, raw = tool.entities.unpack_block(merged)
        # Fixture's final entity uses the incoming template at index one.
        self.assertEqual(raw[-3:], b'\x01\x00\x00')
        damaged = tool.entities.pack_block(head, raw[:-3] + bytes(3))
        with self.assertRaisesRegex(ValueError, 'template identity'):
            tool.verify_entities(damaged, chunk(self.second), chunk(self.first))

    def test_duplicate_and_overlap(self):
        with self.assertRaisesRegex(ValueError, 'already contains'):
            tool.transfer(self.first, self.first)
        with self.assertRaisesRegex(ValueError, 'overlaps'):
            tool.transfer(fixture('Nearby', 3, 10), self.first)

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
            def run(*args):
                return subprocess.run([sys.executable, Path(tool.__file__), '--flameforger-tools',
                                       self.readers, '--steam-root', root, *args],
                                      capture_output=True, text=True)
            listing = run('list')
            self.assertEqual(listing.returncode, 0, listing.stderr)
            self.assertIn('New | Steam slot 3', listing.stdout)
            self.assertIn('Ambiguous world', run('--dry-run', 'First', 'New').stderr)
            output = root / 'candidate.ksd'
            preview = run('--dry-run', 'First', 'Local:1', output)
            self.assertEqual(preview.returncode, 0, preview.stderr)
            self.assertIn('0 → 1 altars', preview.stdout)
            self.assertFalse(output.exists())
            output.write_bytes(b'keep')
            self.assertNotEqual(run('First', 'Local:1', output).returncode, 0)
            self.assertEqual(output.read_bytes(), b'keep')


if __name__ == '__main__':
    unittest.main()
