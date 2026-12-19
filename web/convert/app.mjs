// Page logic for the RIGS converter. The work happens in convert-worker.mjs.
const $ = id => document.getElementById(id);
const fileInput = $('file'), drop = $('drop'), go = $('go'), stop = $('stop'), bar = $('bar'), stage = $('stage'), result = $('result');
let file = null, worker = null, view = null;

const mb = n => n >= 1e9 ? (n / 1e9).toFixed(2) + ' GB' : (n / 1e6).toFixed(1) + ' MB';
const count = n => n.toLocaleString('en-US');

function choose(f) {
  if (!f) return;
  file = f; $('pick').textContent = `${f.name} · ${mb(f.size)}`;
  go.disabled = !!worker; result.style.display = 'none';
}
fileInput.addEventListener('change', () => choose(fileInput.files[0]));
drop.addEventListener('dragover', e => { e.preventDefault(); drop.classList.add('over'); });
drop.addEventListener('dragleave', () => drop.classList.remove('over'));
drop.addEventListener('drop', e => { e.preventDefault(); drop.classList.remove('over'); choose(e.dataTransfer.files[0]); });

function show(html, bad) { view?.dispose(); view = null; result.innerHTML = html; result.className = bad ? 'bad' : ''; result.style.display = 'block'; }
function text(s) { const d = document.createElement('div'); d.textContent = s; return d.innerHTML; }

// A view of the result to turn and zoom, drawn from the 200,000 splat level.
async function look(r) {
  const p = r.preview, box = document.createElement('div');
  box.id = 'view';
  box.innerHTML = `<canvas></canvas><p>Preview with ${count(p.count)} of ${count(r.splats)} splats, base colours only. Drag to turn, scroll to zoom,
    right-drag or Shift-drag to move, double-click to reset. <button type="button" class="secondary small">Flip</button></p>`;
  result.append(box);
  try {
    const {preview} = await import('./preview.mjs');
    if (!box.isConnected) return;
    view = preview(box.querySelector('canvas'), p);
    box.querySelector('button').addEventListener('click', () => view?.flip());
  } catch (e) { box.textContent = 'No preview: ' + (e.message || e); }
}

$('collider').addEventListener('change', e => { $('colliderRow').hidden = !e.target.checked; });

go.addEventListener('click', async () => {
  const scale = Number($('scale').value);
  if (!file) return;
  if (!(scale > 0)) { show('Scale must be above zero.', true); return; }
  const collider = $('collider').checked ? {triangles: Number($('triangles').value), area: Number($('area').value) || 0} : null;
  if (collider && !(collider.triangles >= 100 && collider.triangles <= 50000)) { show('Use 100 to 50,000 triangles for the collider.', true); return; }
  if (collider && collider.area < 0) { show('The collider area cannot be negative.', true); return; }
  const outName = file.name.replace(/\.[^.]+$/, '') + '.rigs';
  let handle = null;
  // Chrome and Edge write straight to disk, so large spatial archives never sit in memory.
  if (window.showSaveFilePicker) {
    try { handle = await showSaveFilePicker({suggestedName: outName, types: [{description: 'RIGS archive', accept: {'application/octet-stream': ['.rigs']}}]}); }
    catch (e) { if (e.name === 'AbortError') return; }
  }
  worker = new Worker(new URL('./convert-worker.mjs', import.meta.url), {type: 'module'});
  go.disabled = true; stop.disabled = false; result.style.display = 'none'; bar.value = 0; stage.textContent = 'Starting';
  worker.onmessage = ({data}) => {
    if (data.type === 'progress') { bar.value = data.fraction; stage.textContent = `${data.stage} · ${Math.round(data.fraction * 100)}%`; return; }
    worker.terminate(); worker = null; go.disabled = !file; stop.disabled = true;
    if (data.type === 'error') {
      bar.value = 0; stage.textContent = '';
      show(data.cancelled ? 'Cancelled. No file was written.' : 'Conversion failed: ' + text(data.message), !data.cancelled);
      return;
    }
    const r = data.result; bar.value = 1; stage.textContent = 'Done';
    let link = '';
    if (data.blob) {
      const url = URL.createObjectURL(data.blob);
      link = `<p><a href="${url}" download="${text(outName)}">Download ${text(outName)}</a> · ${mb(data.blob.size)}</p>`;
      const a = document.createElement('a'); a.href = url; a.download = outName; a.click();
    }
    show(`<strong>${text(handle ? handle.name : outName)} is ready.</strong>${link}
      <dl><dt>Type</dt><dd>${r.profile === 'spatial-gs-1' ? `Spatial, ${count(r.cells)} cells` : 'Static, two tiers'}</dd>
      <dt>Splats</dt><dd>${count(r.splats)}${r.skipped ? ` (${count(r.skipped)} unusable left out)` : ''}</dd>
      <dt>Levels</dt><dd>${r.levels.map(count).join(' · ')}</dd>
      <dt>Harmonics</dt><dd>${r.harmonics} coefficients</dd>
      ${r.collider ? `<dt>Collider</dt><dd>${r.collider.triangles ? `${count(r.collider.triangles)} triangles, ${r.collider.size.map(v => +v.toPrecision(3)).join(' × ')} units` : 'No surface found, left out'}</dd>` : ''}
      <dt>Time</dt><dd>${r.seconds.toFixed(1)} s</dd></dl>`);
    if (r.preview) look(r);
  };
  worker.onerror = e => { show('The converter stopped: ' + text(e.message || 'unknown error'), true); worker?.terminate(); worker = null; go.disabled = !file; stop.disabled = true; };
  worker.postMessage({type: 'start', file, handle, scale, collider});
});
stop.addEventListener('click', () => { worker?.postMessage({type: 'cancel'}); stop.disabled = true; stage.textContent = 'Cancelling'; });
