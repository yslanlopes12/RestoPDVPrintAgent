export function renderPos80Raster(bytes) {
  const bands = [];
  let width = 0;
  let height = 0;

  for (let offset = 0; offset + 2 < bytes.length;) {
    // ESC J avança o papel entre as faixas raster geradas pelo driver.
    if (bands.length && bytes[offset] === 0x1b && bytes[offset + 1] === 0x4a) {
      height += bytes[offset + 2];
      offset += 3;
      continue;
    }
    if (offset + 8 > bytes.length || bytes[offset] !== 0x1d ||
        bytes[offset + 1] !== 0x76 || bytes[offset + 2] !== 0x30 ||
        ![0, 48].includes(bytes[offset + 3])) {
      offset++;
      continue;
    }

    const stride = bytes.readUInt16LE(offset + 4);
    const rows = bytes.readUInt16LE(offset + 6);
    const end = offset + 8 + stride * rows;
    if (!stride || !rows || stride > 128 || end > bytes.length) {
      throw new Error('Faixa raster inválida na captura.');
    }
    bands.push({ stride, rows, start: offset + 8, y: height });
    width = Math.max(width, stride * 8);
    height += rows;
    offset = end;
  }
  if (!bands.length) return null;
  if (height > 20_000 || width * height > 8_000_000) throw new Error('Captura longa demais para a prévia.');

  const rowSize = Math.ceil(width * 3 / 4) * 4;
  const bmp = Buffer.alloc(54 + rowSize * height, 255);
  bmp.fill(0, 0, 54);
  bmp.write('BM');
  bmp.writeUInt32LE(bmp.length, 2);
  bmp.writeUInt32LE(54, 10);
  bmp.writeUInt32LE(40, 14);
  bmp.writeInt32LE(width, 18);
  bmp.writeInt32LE(-height, 22); // Primeira linha no topo do arquivo.
  bmp.writeUInt16LE(1, 26);
  bmp.writeUInt16LE(24, 28);
  for (const { stride, rows, start, y } of bands) {
    for (let row = 0; row < rows; row++) {
      for (let x = 0; x < stride * 8; x++) {
        const pixel = bytes[start + row * stride + (x >> 3)];
        if (pixel & (0x80 >> (x & 7))) {
          const position = 54 + (y + row) * rowSize + x * 3;
          bmp.fill(0, position, position + 3);
        }
      }
    }
  }
  return bmp;
}
