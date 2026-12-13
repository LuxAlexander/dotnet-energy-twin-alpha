// Ruft die echte Geräte-API in der lokalen Swagger UI auf und belegt die Antwort.
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdtemp, readFile, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';

const [edge, web, output, evidence] = process.argv.slice(2);
const profile = await mkdtemp(join(output, 'swagger-edge-'));
const browser = spawn(edge, ['--headless=new', '--disable-gpu', '--no-first-run', '--disable-background-networking',
    '--remote-debugging-port=0', `--user-data-dir=${profile}`, 'about:blank'], { windowsHide: true, stdio: 'ignore' });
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
    const pending = new Map(), errors = [], statuses = new Map();
    socket.addEventListener('message', event => {
        const reply = JSON.parse(event.data);
        if (reply.method === 'Runtime.exceptionThrown') errors.push(reply.params.exceptionDetails.text);
        if (reply.method === 'Network.responseReceived') {
            const { url, status } = reply.params.response;
            statuses.set(url, status);
        }
        if (reply.id) {
            pending.get(reply.id)?.(reply);
            pending.delete(reply.id);
        }
    });
    const send = async (method, params = {}) => {
        const id = ++next;
        const reply = await new Promise(resolve => {
            pending.set(id, resolve);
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
        const { data } = await send('Page.captureScreenshot', { format: 'png' });
        await writeFile(join(output, name), Buffer.from(data, 'base64'));
    };

    await send('Runtime.enable');
    await send('Network.enable');
    await send('Emulation.setDeviceMetricsOverride', { width: 1440, height: 1000, mobile: false, deviceScaleFactor: 1 });
    await send('Page.navigate', { url: `${web}/swagger/index.html` });
    const samples = Object.entries(JSON.parse(evidence));
    await poll(`${JSON.stringify(samples.map(([, [m]]) => m))}.every(m => [...document.querySelectorAll('.opblock-summary-path')].some(p => p.textContent.endsWith('/' + m)))`, 'vier Geräteoperationen');
    await screenshot('swagger-geraete.png');

    for (const [device, [measurement, simulationId, fromUtc, messageId]] of samples) {
        if (!['battery', 'cold_room'].includes(measurement)) continue;
        const block = `([...document.querySelectorAll('.opblock')].find(b => b.querySelector('.opblock-summary-path')?.textContent.endsWith('/${measurement}')))`;
        await evaluate(`${block}.querySelector('.opblock-summary-control').click()`);
        await poll(`!!${block}.querySelector('.try-out__btn')`, `Swagger-Formular ${device}`);
        await evaluate(`${block}.querySelector('.try-out__btn').click()`);
        await poll(`!!${block}.querySelector('.execute')`, `Swagger-Ausführung ${device}`);
        for (const [name, value] of Object.entries({ simulationId, deviceId: device, fromUtc, limit: '1' })) {
            await evaluate(`${block}.querySelector('tr[data-param-name="${name}"] input').select()`);
            await send('Input.insertText', { text: value });
        }
        await evaluate(`${block}.querySelector('.execute').click()`);
        try {
            await poll(`${block}.querySelector('.live-responses-table')?.textContent.includes(${JSON.stringify(messageId)})`, `Swagger-Antwort ${device}`);
        } catch (error) {
            console.error(await evaluate(`${block}.innerText.slice(0, 2500)`));
            throw error;
        }
        const response = [...statuses].find(([url]) => url.startsWith(web + '/api/v1/simulations/') &&
            new URL(url).pathname.endsWith(`/${measurement}`) && new URL(url).searchParams.get('deviceId') === device);
        assert.equal(response?.[1], 200);
        await evaluate(`${block}.querySelector('.responses-wrapper').scrollIntoView({ block: 'start' })`);
        await screenshot(`swagger-${measurement}.png`);
        await evaluate(`${block}.querySelector('.opblock-summary-control').click()`);
    }
    assert.deepEqual(errors, []);
    console.log('PASS: Edge: Swagger-Übersicht und echte HTTP-200-Antworten für Batterie und Kühlhaus als PNG gespeichert.');
} finally {
    socket?.close();
    browser.kill();
}
