import { createServer } from 'node:net';
import { mkdir, rename, writeFile } from 'node:fs/promises';
import { resolve, join } from 'node:path';
import { randomUUID } from 'node:crypto';
import { renderPos80Raster } from './visualizar-pos80.mjs';

const output = resolve(process.argv[2] ?? './capturas-pos80');
const limit = 16 * 1024 * 1024;
await mkdir(output, { recursive: true });

const server = createServer((socket) => {
  const chunks = [];
  let size = 0;
  socket.setTimeout(30_000, () => socket.destroy());
  socket.on('error', () => console.error('Conexão de impressão interrompida.'));
  socket.on('data', (chunk) => {
    size += chunk.length;
    if (size > limit) {
      socket.destroy(new Error('Captura excede 16 MiB.'));
      return;
    }
    chunks.push(chunk);
  });
  socket.on('end', async () => {
    if (size === 0) return;
    const name = 'pos80-' + randomUUID();
    try {
      const temporary = join(output, name + '.tmp');
      const capture = Buffer.concat(chunks, size);
      await writeFile(temporary, capture, { flag: 'wx' });
      await rename(temporary, join(output, name + '.bin'));
      console.log(`Trabalho capturado: ${name}.bin (${size} bytes)`);
      try {
        const preview = renderPos80Raster(capture);
        if (preview) await writeFile(join(output, name + '.bmp'), preview, { flag: 'wx' });
        else console.log('Nenhuma faixa raster compatível para visualizar.');
      } catch {
        console.error('A captura foi preservada. Não foi possível renderizar a prévia.');
      }
    } catch {
      console.error('Não foi possível gravar o trabalho capturado.');
    }
  });
});

server.on('error', (error) => {
  console.error('Simulador indisponível:', error.code ?? 'erro local');
  process.exitCode = 1;
});
server.listen(19100, '127.0.0.1', () => console.log('POS-80 de teste escutando em 127.0.0.1:19100.'));
