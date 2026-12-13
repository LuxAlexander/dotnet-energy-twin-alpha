// Optionale Browserprüfung der echten PV-Seite im isolierten LB05-Probelauf.
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdtemp, readFile, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';

const [edge, web, simulation, logDir, time] = process.argv.slice(2);
const profile = await mkdtemp(join(logDir, 'pv-edge-'));
const browser = spawn(edge, ['--headless=new', '--disable-gpu', '--no-first-run', '--no-default-browser-check',
    '--disable-background-networking', '--remote-debugging-port=0', `--user-data-dir=${profile}`, 'about:blank'],
    { windowsHide: true, stdio: 'ignore' });
let socket;
async function until(get, label) {
    for (let i = 0; i < 80; i++) {
        const result = await get();
        if (result) return result;
        await delay(250);
    }
    throw new Error(`Nicht erreicht: ${label}`);
}
try {
    const port = await until(async () => {
        try { return (await readFile(join(profile, 'DevToolsActivePort'), 'utf8')).split(/\r?\n/)[0]; }
        catch (error) { if (error.code !== 'ENOENT') throw error; }
    }, 'Edge DevTools');
    const pages = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
    socket = new WebSocket(pages.find(target => target.type === 'page').webSocketDebuggerUrl);
    await new Promise((resolve, reject) => {
        socket.addEventListener('open', resolve, { once: true });
        socket.addEventListener('error', reject, { once: true });
    });
    let next = 0;
    const messages = new Map(), errors = [];
    socket.addEventListener('message', event => {
        const message = JSON.parse(event.data);
        if (message.method === 'Runtime.exceptionThrown') errors.push(message.params.exceptionDetails.text);
        if (message.id) {
            messages.get(message.id)?.(message);
            messages.delete(message.id);
        }
    });
    const send = async (method, params = {}) => {
        const id = ++next;
        const reply = await new Promise(resolve => {
            messages.set(id, resolve);
            socket.send(JSON.stringify({ id, method, params }));
        });
        assert.ok(!reply.error, JSON.stringify(reply.error));
        return reply.result;
    };
    const evaluate = async expression => {
        const reply = await send('Runtime.evaluate', { expression, returnByValue: true });
        assert.ok(!reply.exceptionDetails, JSON.stringify(reply.exceptionDetails));
        return reply.result.value;
    };
    const poll = (expression, label) => until(() => evaluate(expression), label);
    const screenshot = async name => {
        await evaluate("document.getElementById('pv-history').scrollIntoView({ block: 'start' })");
        const { data } = await send('Page.captureScreenshot', { format: 'png' });
        await writeFile(join(logDir, name), Buffer.from(data, 'base64'));
    };
    const change = (id, value) => evaluate(`(() => { const input = document.getElementById(${JSON.stringify(id)}); input.value = ${JSON.stringify(value)}; input.dispatchEvent(new Event('change', { bubbles: true })); })()`);
    await send('Runtime.enable');
    await send('Page.navigate', { url: `${web}/module/PV-01` });
    await poll("document.getElementById('pv-history-runs') !== null", 'Historienbereich');
    // Ein Klick vor dem Aufbau des Blazor-Kanals hat noch keinen Handler.
    await until(async () => await evaluate("document.getElementById('pv-history-run') !== null || (document.getElementById('pv-history-runs').click(), false)"), 'Laufauswahl');
    await poll(`Array.from(document.querySelectorAll('#pv-history-run option')).some(o => o.value === ${JSON.stringify(simulation)})`, 'erwarteter Testlauf');
    await change('pv-history-run', simulation);
    await poll("document.querySelector('#pv-history-device')?.value === 'PV-71'", 'gespeicherte PV-Instanz');
    await evaluate("document.getElementById('pv-history-load').click()");
    await poll("document.querySelector('#pv-history-chart path[data-series]')?.getAttribute('d')?.length > 2", 'gefülltes Leistungsdiagramm');
    const action = await evaluate("document.getElementById('pv-history-download').href");
    const points = (await (await fetch(action)).text()).trim().split('\n').map(JSON.parse);
    assert.ok(points.some(point => point.values.abschnittsenergie > 0));
    assert.ok(points.every(point => point.deviceId === 'PV-71'));
    await send('Emulation.setDeviceMetricsOverride', { width: 1280, height: 900, mobile: false, deviceScaleFactor: 1 });
    await screenshot('pv-history-wide.png');
    await send('Emulation.setDeviceMetricsOverride', { width: 390, height: 844, mobile: true, deviceScaleFactor: 1 });
    assert.equal(await evaluate("(() => { const p = document.getElementById('pv-history'); return p.scrollWidth <= p.clientWidth + 1; })()"), true);
    await screenshot('pv-history-narrow.png');
    await change('pv-history-to', time.slice(0, 19));
    await evaluate("document.getElementById('pv-history-load').click()");
    await poll("new URL(document.getElementById('pv-history-download')?.href ?? location.href).searchParams.has('to')", 'Zeitfilter im Exportlink');
    const filteredAction = await evaluate("document.getElementById('pv-history-download').href");
    const filtered = await (await fetch(filteredAction)).text();
    assert.ok(!filtered.split('\n').filter(Boolean).map(JSON.parse).some(point => point.simTimeUtc === time));
    await change('pv-history-from', '2020-03-21T12:00:00');
    await evaluate("document.getElementById('pv-history-load').click()");
    await poll("document.getElementById('pv-history').innerText.includes('Ungültiger Zeitraum')", 'Fehleranzeige für vertauschte Zeitgrenzen');
    assert.deepEqual(errors, []);
    console.log('PASS: Edge: Lauf- und Geräteauswahl, Leistungsdiagramm, Exportlink, Zeitfilter und schmale Ansicht geprüft.');
} finally {
    socket?.close();
    browser.kill();
}
