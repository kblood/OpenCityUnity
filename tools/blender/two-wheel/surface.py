"""Write a tileable tangent-space normal map for fine moulded surface texture."""
from math import sqrt
from random import Random
from struct import pack
from zlib import compress, crc32


def chunk(name, data):
    return pack('>I', len(data)) + name + data + pack('>I', crc32(name + data))


def write_micro_normal(path):
    sizes = 64
    random = Random(107)
    heights = [[random.random() * .28 for _ in range(sizes)] for _ in range(sizes)]
    rows = bytearray()
    for y in range(sizes):
        rows.append(0)
        for x in range(sizes):
            dx = heights[y][(x - 1) % sizes] - heights[y][(x + 1) % sizes]
            dy = heights[(y + 1) % sizes][x] - heights[(y - 1) % sizes][x]
            length = sqrt(1 + dx * dx + dy * dy)
            rows.extend(round((.5 + .5 * value / length) * 255) for value in (dx, dy, 1))
    path.write_bytes(b'\x89PNG\r\n\x1a\n'
                     + chunk(b'IHDR', pack('>IIBBBBB', sizes, sizes, 8, 2, 0, 0, 0))
                     + chunk(b'IDAT', compress(rows, 9)) + chunk(b'IEND', b''))
