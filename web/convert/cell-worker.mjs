// Reduces and encodes one cell or one run of splats at a time for convert-worker.mjs.
import {runTask} from './core.mjs';

onmessage = async ({data}) => {
  try {
    const r = await runTask(data), transfer = [];
    // Setting the palette has no result and no answer.
    if (!r) return;
    if (r.rows) transfer.push(r.rows.buffer);
    if (r.fine) transfer.push(r.coarse.buffer, r.fine.buffer, ...r.pages.map(p => p.buffer));
    if (r.solid) transfer.push(r.solid.buffer);
    if (r.shown) transfer.push(r.shown.buffer);
    postMessage({ok: r}, transfer);
  } catch (e) {
    postMessage({error: e.message || String(e)});
  }
};
