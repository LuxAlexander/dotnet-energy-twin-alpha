"""LB05-Nachweis DC-Ladesäule: Modbus → Gateway → RabbitMQ → Persistenzdienst → InfluxDB, isoliert.

Startet eigene RabbitMQ- und InfluxDB-Container auf freien Loopback-Ports sowie echte Prozesse für Master,
Ladesäule, Gateway und Worker ohne sichtbare Konsole. Ein unabhängiger MQTT-Empfänger beobachtet echte
Gerätenachrichten; die Flux-Abfrage sucht genau einen Punkt mit derselben Nachrichtenkennung.
Optional: ungültige Nachricht einspeisen (--invalid-message) und InfluxDB mit demselben Volume neu starten
(--restart-influx). Beendet nur die eigenen Prozesse und Container; Live-Sim-Data wird nicht angesprochen.
"""
import argparse
import csv
import io
import json
import os
import secrets
import socket
import subprocess
import time
import urllib.request
import uuid
from datetime import datetime, timedelta, timezone
from pathlib import Path

ROOT = Path.cwd()
parser = argparse.ArgumentParser(description="LB05-Nachweis Ladesäule; aus dem Repository-Hauptordner starten.")
parser.add_argument("--log-dir", required=True, type=Path, help="Eigener Ordner für lokale Prüfprotokolle")
parser.add_argument("--invalid-message", action="store_true", help="Ungültige Nachricht einspeisen, Worker muss weiterlaufen")
parser.add_argument("--restart-influx", action="store_true", help="Punkt nach InfluxDB-Neustart mit demselben Volume lesen")
options = parser.parse_args()
log_dir = options.log_dir.resolve()
log_dir.mkdir(parents=True, exist_ok=True)

BIN = 'bin/Debug/net10.0'
WORKER = ROOT / f'src/TelemetryPersistence/{BIN}/TelemetryPersistence.dll'
MASTER = ROOT / f'src/SimulationMaster/{BIN}/SimulationMaster.dll'
CHARGER = ROOT / f'src/Devices/DualPortCharger/{BIN}/DualPortCharger.dll'
GATEWAY = ROOT / f'src/ModbusRabbitGateway/{BIN}/ModbusRabbitGateway.dll'
for artifact in (WORKER, MASTER, CHARGER, GATEWAY):
    if not artifact.is_file():
        raise AssertionError(f'Erwartetes Artefakt fehlt (erst dotnet build EnergyTwin.sln): {artifact.name}')

DEVICE = 'DC-01'
TOPIC = f'energytwin/devices/{DEVICE}/measurements'
START = '2026-01-15 06:00'
suffix = uuid.uuid4().hex[:8]
broker = f'lb05-charger-mqtt-{suffix}'
db = f'lb05-charger-influx-{suffix}'
bucket = f'lb05-test-{suffix}'
org = 'lb05-probe'
password = secrets.token_hex(16)
token = secrets.token_hex(32)
client_id = f'lb05-charger-probe-{suffix}'
env = dict(os.environ, RABBITMQ_DEFAULT_USER='probe', RABBITMQ_DEFAULT_PASS=password,
           DOCKER_INFLUXDB_INIT_MODE='setup', DOCKER_INFLUXDB_INIT_USERNAME='probe',
           DOCKER_INFLUXDB_INIT_PASSWORD=password, DOCKER_INFLUXDB_INIT_ORG=org,
           DOCKER_INFLUXDB_INIT_BUCKET=bucket, DOCKER_INFLUXDB_INIT_ADMIN_TOKEN=token,
           ENERGYTWIN_MQTT_USER='probe', ENERGYTWIN_MQTT_PASSWORD=password, ENERGYTWIN_INFLUX_TOKEN=token)

containers, processes, logs = [], [], []


def docker(*args):
    return subprocess.check_output(['docker', *args], env=env, text=True, stderr=subprocess.STDOUT, timeout=100).strip()


def eventually(action, seconds=100):
    end = time.monotonic() + seconds
    last = None
    while time.monotonic() < end:
        try:
            if value := action():
                return value
        except (OSError, subprocess.SubprocessError, ValueError) as error:
            last = error
        time.sleep(0.35)
    raise AssertionError(f'Bereitschaft/Ergebnis blieb aus ({type(last).__name__})')


def start(name, port, image, extra, auto_remove=True):
    docker('run', '--pull', 'never', *(('--rm',) if auto_remove else ()), '-d', '--name', name,
           '-p', f'127.0.0.1::{port}', *extra, image)
    containers.append((name, auto_remove))
    return int(docker('port', name, f'{port}/tcp').rsplit(':', 1)[1])


def spawn(binary, *args):
    path = log_dir / f'{suffix}-{len(processes):02}-{binary.stem}.log'
    with path.open('w', encoding='utf-8') as output:
        process = subprocess.Popen(['dotnet', str(binary), *args], stdin=subprocess.DEVNULL, stdout=output,
                                   stderr=subprocess.STDOUT, env=env, cwd=log_dir,
                                   creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
    logs.append(path)
    processes.append(process)
    return process, path


def terminate(process):
    if process.poll() is None:
        process.terminate()
        process.wait(timeout=10)


def free_port():
    with socket.socket() as binding:
        binding.bind(('127.0.0.1', 0))
        return binding.getsockname()[1]


# --- minimales MQTT 3.1.1 für einen unabhängigen Beobachter -------------------------------------------------------
def text(s):
    b = s.encode()
    return len(b).to_bytes(2, 'big') + b


def send(conn, kind, body):
    size, rem = len(body), bytearray()
    while True:
        chunk, size = size % 128, size // 128
        rem.append(chunk | (128 if size else 0))
        if not size:
            break
    conn.sendall(bytes([kind]) + rem + body)


def packet(stream):
    kind = stream.read(1)[0]
    size, factor = 0, 1
    while True:
        byte = stream.read(1)[0]
        size += (byte & 127) * factor
        if byte < 128:
            return kind, stream.read(size)
        factor *= 128


def connect(port, name):
    conn = socket.create_connection(('127.0.0.1', port), timeout=15)
    stream = conn.makefile('rb')
    send(conn, 0x10, text('MQTT') + b'\x04\xc2\x00\x1e' + text(name) + text('probe') + text(password))
    assert packet(stream) == (0x20, b'\x00\x00'), 'Beobachter-Anmeldung abgelehnt'
    return conn, stream


def observe(port, count):
    """Sammelt echte Messwertnachrichten der Säule mit Laufkennung und gültiger Qualität."""
    conn, stream = connect(port, f'lb05-observer-{suffix}')
    with conn, stream:
        send(conn, 0x82, b'\x00\x01' + text(TOPIC) + b'\x00')
        assert packet(stream)[0] == 0x90
        samples = []
        while len(samples) < count:
            kind, payload = packet(stream)
            if kind & 0xF0 != 0x30:
                continue
            length = int.from_bytes(payload[:2], 'big')
            message = json.loads(payload[2 + length:])
            power = next((m['value'] for m in message.get('measurements', []) if m.get('key') == 'wirkleistung'), None)
            # Nur Stände, an denen die Säule lädt: ein Wert ungleich 0 belegt die Übertragung eindeutiger
            if message.get('masterSession') and message.get('qualityReason') == 'running' and power:
                samples.append(message)
        return samples


def publish_invalid(port):
    conn, stream = connect(port, f'lb05-injector-{suffix}')
    with conn, stream:
        body = json.dumps({'schemaVersion': 1, 'deviceId': DEVICE, 'measurements': 'kaputt'}).encode()
        send(conn, 0x32, text(TOPIC) + b'\x00\x07' + body)                     # QoS 1, Paket-ID 7
        assert packet(stream) == (0x40, b'\x00\x07'), 'Broker hat die ungültige Nachricht nicht angenommen'


# --- InfluxDB -----------------------------------------------------------------------------------------------------
def http(url, data=None):
    headers = {'Authorization': f'Token {token}'}
    if data is not None:
        headers.update({'Content-Type': 'application/json', 'Accept': 'application/csv'})
    with urllib.request.urlopen(urllib.request.Request(url, data, headers), timeout=5) as response:
        return response.read().decode()


def flux_for(sample):
    """Abfrage über die virtuelle Zeit: ±1 h um die Modellzeit des Punkts, eingeschränkt auf Gerät und Lauf."""
    sim = datetime.fromisoformat(sample['simTime']).replace(tzinfo=timezone.utc)
    start, stop = ((sim + timedelta(hours=h)).strftime('%Y-%m-%dT%H:%M:%SZ') for h in (-1, 1))
    session = uuid.UUID(sample['masterSession']).hex
    return (f'from(bucket: "{bucket}")\n'
            f'  |> range(start: {start}, stop: {stop})\n'
            f'  |> filter(fn: (r) => r._measurement == "charger" and r.device_id == "{DEVICE}" and\n'
            f'                       r.master_session == "{session}" and r.run_id == "{sample["runId"]}")\n'
            '  |> pivot(rowKey: ["_time"], columnKey: ["_field"], valueColumn: "_value")')


def query(base, flux):
    raw = http(base + '/api/v2/query?org=' + org,
               json.dumps({'query': flux, 'dialect': {'annotations': [], 'header': True}}).encode())
    return list(csv.DictReader(io.StringIO(raw)))


def stored(base, sample):
    return [row for row in query(base, flux_for(sample)) if row.get('message_id') == sample['messageId']]


def count_points(base):
    flux = (f'from(bucket: "{bucket}") |> range(start: 2026-01-01T00:00:00Z, stop: 2027-01-01T00:00:00Z) '
            '|> filter(fn: (r) => r._measurement == "charger" and r._field == "seq") |> count()')
    rows = query(base, flux)
    return int(rows[0]['_value']) if rows else 0


try:
    bp = start(broker, 1883, 'rabbitmq:4.4.0-management',
               ['-e', 'RABBITMQ_DEFAULT_USER', '-e', 'RABBITMQ_DEFAULT_PASS', '--mount',
                f'type=bind,source={ROOT / "docker" / "enabled_plugins"},target=/etc/rabbitmq/enabled_plugins,readonly'])
    dp = start(db, 8086, 'influxdb:2.9.1',
               [arg for key in env if key.startswith('DOCKER_INFLUXDB_INIT_') for arg in ('-e', key)],
               auto_remove=not options.restart_influx)
    base = f'http://127.0.0.1:{dp}'
    eventually(lambda: json.loads(http(base + '/health')).get('status') == 'pass')
    eventually(lambda: json.loads(http(base + '/api/v2/buckets?org=' + org)).get('buckets'))
    eventually(lambda: '1883' in docker('exec', broker, 'rabbitmq-diagnostics', '-q', 'listeners'))

    worker, worker_log = spawn(WORKER, '--Mqtt:Port', str(bp), '--Mqtt:ClientId', client_id,
                               '--Mqtt:EnvFile', 'nicht-vorhanden.env', '--Influx:Url', base,
                               '--Influx:Organization', org, '--Influx:Bucket', bucket)
    eventually(lambda: 'Telemetrie-Abos bereit' in worker_log.read_text(encoding='utf-8', errors='replace'))
    master_port, modbus_port = free_port(), free_port()
    spawn(MASTER, '--port', str(master_port), '--start', START, '--speed', '600', '--autostart')
    spawn(CHARGER, '--id', DEVICE, '--master', f'127.0.0.1:{master_port}', '--modbus-port', str(modbus_port),
          '--weather', 'off', '--seed', '42', '--output', str(log_dir))
    spawn(GATEWAY, '--device', f'{DEVICE}=127.0.0.1:{modbus_port}', '--broker', f'127.0.0.1:{bp}', '--interval', '1')

    samples = observe(bp, 8)
    # Je Modellzeit speichert der Worker die erste Nachricht; eine beobachtete Wiederholung hat keinen eigenen Punkt.
    sample, rows = eventually(lambda: next(((s, r) for s in samples if (r := stored(base, s))), None))
    assert len(rows) == 1, rows
    row = rows[0]
    metric = next(m for m in sample['measurements'] if m['key'] == 'wirkleistung')
    assert metric['unit'] == 'kW', metric
    assert row['device_id'] == sample['deviceId'] == DEVICE, (row, sample)
    assert float(row['wirkleistung']) == metric['value'], (row['wirkleistung'], metric)
    assert row['_time'] == sample['simTime'] + 'Z', (row['_time'], sample['simTime'])
    assert row['run_id'] == str(sample['runId']) and row['seq'] == str(sample['seq'])
    assert row['quality'] == sample['quality']
    trace = {'mqtt': {k: sample[k] for k in ('deviceId', 'simTime', 'runId', 'seq', 'masterSession', 'messageId', 'quality')}
                     | {'wirkleistung': metric},
             'influx': {k: row[k] for k in ('_time', 'device_id', 'master_session', 'run_id', 'seq', 'message_id',
                                            'quality', 'wirkleistung', 'kumulierte_energie')}}
    print(json.dumps(trace, ensure_ascii=False, indent=2))
    print('Flux-Abfrage:\n' + flux_for(sample))
    print('PASS: echte RabbitMQ-Nachricht der Ladesäule stimmt mit genau einem InfluxDB-Punkt überein '
          '(Gerät, Wirkleistung mit Einheit kW, Simulationszeit).')

    if options.invalid_message:
        before = count_points(base)
        publish_invalid(bp)
        # Konsolenprotokoll des Workers in der Codepage des Systems: nur den ASCII-Teil der Meldung suchen
        eventually(lambda: 'ltige Telemetrie-Nachricht verworfen' in worker_log.read_text(encoding='utf-8', errors='replace'), 15)
        eventually(lambda: count_points(base) > before, 30)
        assert worker.poll() is None, 'Worker hat sich nach der ungültigen Nachricht beendet.'
        print(f'PASS: ungültige Nachricht gemeldet und quittiert; Worker läuft weiter, Punkte {before} → {count_points(base)}.')

    if options.restart_influx:
        for process in reversed(processes):
            terminate(process)
        mounts_format = '{{range .Mounts}}{{if eq .Type "volume"}}{{println .Destination .Name}}{{end}}{{end}}'
        mounts = docker('inspect', '--format', mounts_format, db)
        assert '/var/lib/influxdb2 ' in mounts, mounts
        docker('restart', '--time', '5', db)
        assert docker('inspect', '--format', mounts_format, db) == mounts
        port = int(docker('port', db, '8086/tcp').rsplit(':', 1)[1])
        after = eventually(lambda: stored(f'http://127.0.0.1:{port}', sample))
        assert after == rows, (rows, after)
        print('PASS: identischer Messpunkt nach InfluxDB-Neustart mit demselben Datenvolume, ohne schreibenden Worker.')
except Exception:
    for path in logs:
        print(f'{path.name}:\n' + path.read_text(encoding='utf-8', errors='replace')
              .replace(password, '[Passwort]').replace(token, '[Token]')[-2500:])
    raise
finally:
    for process in reversed(processes):
        terminate(process)
    for name, auto_remove in reversed(containers):
        docker('stop', '--time', '4', name)
        if not auto_remove:
            docker('rm', '--volumes', name)
