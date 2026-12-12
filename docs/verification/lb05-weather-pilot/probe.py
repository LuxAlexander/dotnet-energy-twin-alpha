"""Isolierter LB05-Rauchtest mit den echten Engine- und Broker-Prozessen."""
import argparse
import csv
import io
import json
import os
import secrets
import socket
import subprocess
import time
import urllib.error
import urllib.request
import uuid
from pathlib import Path

ROOT = Path.cwd()
parser = argparse.ArgumentParser(description="Isolierter Wetter-Pilot; aus dem Repository-Hauptordner starten.")
parser.add_argument("--log-dir", required=True, type=Path, help="Eigener Ordner für lokale Prüfprotokolle")
parser.add_argument("--reject-first-write", action="store_true", help="Schreibablehnung und Wiederzustellung nach Worker-Neustart nachweisen")
parser.add_argument("--restart-influx", action="store_true", help="Punkt nach InfluxDB-Neustart mit demselben Volume lesen")
options = parser.parse_args()
log_dir = options.log_dir.resolve()
log_dir.mkdir(parents=True, exist_ok=True)
WORKER = ROOT / 'src/TelemetryPersistence/bin/Debug/net10.0/TelemetryPersistence.dll'
MASTER = ROOT / 'src/SimulationMaster/bin/Debug/net10.0/SimulationMaster.dll'
WEATHER = ROOT / 'src/WeatherSimulator/bin/Debug/net10.0/WeatherSimulator.dll'

def check_artifact(path):
    if not path.is_file():
        raise AssertionError(f'Erwartetes ausführbares Artefakt fehlt: {path.name}')

for artifact in (WORKER, MASTER, WEATHER):
    check_artifact(artifact)

suffix = uuid.uuid4().hex[:8]
broker = f'lb05-mqtt-{suffix}'
db = f'lb05-influx-{suffix}'
bucket = f'lb05-test-{suffix}'
password = secrets.token_hex(16)
token = secrets.token_hex(32)
rejected_token = secrets.token_hex(32)
client_id = f'lb05-probe-{suffix}'
org = 'lb05-probe'
env = dict(os.environ, RABBITMQ_DEFAULT_USER='probe', RABBITMQ_DEFAULT_PASS=password,
           DOCKER_INFLUXDB_INIT_MODE='setup', DOCKER_INFLUXDB_INIT_USERNAME='probe',
           DOCKER_INFLUXDB_INIT_PASSWORD=password, DOCKER_INFLUXDB_INIT_ORG=org,
           DOCKER_INFLUXDB_INIT_BUCKET=bucket, DOCKER_INFLUXDB_INIT_ADMIN_TOKEN=token,
           ENERGYTWIN_MQTT_USER='probe', ENERGYTWIN_MQTT_PASSWORD=password,
           ENERGYTWIN_INFLUX_TOKEN=token)

containers = []
processes = []
logs = []

def docker(*args):
    return subprocess.check_output(['docker', *args], env=env, text=True, stderr=subprocess.STDOUT, timeout=100).strip()

def eventually(action, seconds=100):
    end = time.monotonic() + seconds
    last = None
    while time.monotonic() < end:
        try:
            if value := action():
                return value
        except (OSError, subprocess.SubprocessError) as error:
            last = error
        time.sleep(0.35)
    raise AssertionError(f'Bereitschaft/Ergebnis blieb aus ({type(last).__name__})')

def start(name, port, image, extra, auto_remove=True):
    removal = ('--rm',) if auto_remove else ()
    docker('run', '--pull', 'never', *removal, '-d', '--name', name, '-p', f'127.0.0.1::{port}', *extra, image)
    containers.append((name, auto_remove))
    return int(docker('port', name, f'{port}/tcp').rsplit(':', 1)[1])

def spawn(binary, *args, extra=None):
    path = log_dir / f'{suffix}-{len(processes):02}-{binary.stem}.log'
    service_env = dict(env, **(extra or {}))
    with path.open('w', encoding='utf-8') as output:
        process = subprocess.Popen(['dotnet', str(binary), *args], stdin=subprocess.DEVNULL, stdout=output,
                                   stderr=subprocess.STDOUT, env=service_env, creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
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

def text(s):
    b = s.encode()
    return len(b).to_bytes(2, 'big') + b

def send(conn, kind, body):
    size = len(body)
    rem = bytearray()
    while True:
        chunk = size % 128
        size //= 128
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

def http(url, data=None):
    headers = {'Authorization': f'Token {token}'}
    if data is not None:
        headers.update({'Content-Type': 'application/json', 'Accept': 'application/csv'})
    with urllib.request.urlopen(urllib.request.Request(url, data, headers), timeout=5) as response:
        return response.read().decode()

def exact_utc(value):
    assert value.endswith('Z'), value
    seconds, _, fraction = value[:-1].partition('.')
    assert len(fraction) <= 9 and (not fraction or fraction.isdigit()), value
    return seconds, fraction.ljust(9, '0')


def query(base, sample):
    uid = uuid.UUID(sample['masterSession']).hex
    flux = (f'from(bucket: {json.dumps(bucket)}) |> range(start: 2020-03-20T05:00:00Z, stop: 2020-03-23T00:00:00Z) '
            f'|> filter(fn: (r) => r._measurement == "weather" and r.location == "salzburg" and '
            f'r.master_session == "{uid}" and r.run_id == "{sample["runId"]}") '
            '|> pivot(rowKey: ["_time"], columnKey: ["_field"], valueColumn: "_value")')
    raw = http(base + '/api/v2/query?org=' + org, json.dumps({'query': flux, 'dialect': {'annotations': [], 'header': True}}).encode())
    return [row for row in csv.DictReader(io.StringIO(raw)) if row.get('message_id') == sample['messageId']]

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
    worker_args = ('--Mqtt:Port', str(bp), '--Mqtt:ClientId', client_id, '--Mqtt:EnvFile', 'nicht-vorhanden.env',
                   '--Influx:Url', base, '--Influx:Organization', org, '--Influx:Bucket', bucket)
    worker_env = {'ENERGYTWIN_INFLUX_TOKEN': rejected_token} if options.reject_first_write else None
    probe, worker_log = spawn(WORKER, *worker_args, extra=worker_env)
    eventually(lambda: 'Telemetrie-Abos bereit' in worker_log.read_text(encoding='utf-8'))
    master_port = free_port()
    spawn(MASTER, '--port', str(master_port), '--start', '2020-03-20 12:00', '--speed', '60', '--autostart')
    with socket.create_connection(('127.0.0.1', bp), timeout=12) as observer, observer.makefile('rb') as stream:
        send(observer, 0x10, text('MQTT') + b'\x04\xc2\x00\x1e' + text(f'lb05-observer-{suffix}') + text('probe') + text(password))
        assert packet(stream) == (0x20, b'\x00\x00')
        send(observer, 0x82, b'\x00\x01' + text('energytwin/weather/salzburg/measurements') + b'\x00')
        assert packet(stream)[0] == 0x90
        publisher, _ = spawn(WEATHER, '--port', str(free_port()), '--mqtt', '--master', f'127.0.0.1:{master_port}',
                             '--broker', f'127.0.0.1:{bp}', '--env-file', 'nicht-vorhanden.env')
        while True:
            kind, payload = packet(stream)
            assert kind & 0xF0 == 0x30
            length = int.from_bytes(payload[:2], 'big')
            if body := payload[2 + length:]:
                sample = json.loads(body)
                break
    if options.reject_first_write:
        assert probe.wait(timeout=12) == 1, 'Worker beendet die Verarbeitung nach abgelehntem Schreiben nicht.'
        terminate(publisher)
        failure = worker_log.read_text(encoding='utf-8')
        assert 'ohne Quittierung' in failure and 'HTTP 401' in failure, failure
        assert not query(base, sample), 'Der abgelehnte Punkt ist bereits gespeichert.'

        def queued():
            rows = docker('exec', broker, 'rabbitmqctl', '-q', 'list_queues', 'name', 'messages_ready')
            return next((int(name_and_count[-1]) for row in rows.splitlines()
                         if len(name_and_count := row.split()) == 2 and client_id in name_and_count[0]
                         and name_and_count[-1].isdigit() and int(name_and_count[-1]) > 0), 0)

        ready = eventually(queued, seconds=15)
        print(f'PASS: InfluxDB lehnt mit HTTP 401 ab; Worker beendet sich ohne Quittierung, Broker hält {ready} Nachricht(en) bereit.')
        probe, worker_log = spawn(WORKER, *worker_args)
        eventually(lambda: 'Telemetrie-Abos bereit' in worker_log.read_text(encoding='utf-8'), seconds=15)

    rows = eventually(lambda: query(base, sample))
    assert len(rows) == 1, rows
    row = rows[0]
    for key, unit in [('temperature_c', '°C'), ('irradiation_w_m2', 'W/m²')]:
        metric = next(value for value in sample['measurements'] if value['key'] == key)
        assert metric['unit'] == unit and float(row[key]) == metric['value'], (key, row, metric)
    assert exact_utc(row['_time']) == exact_utc(sample['simTimeUtc'])
    assert row['location'] == sample['location'] and row['run_id'] == str(sample['runId'])
    assert row['mode'] == sample['mode'] and row['condition'] == sample['condition']
    assert probe.poll() is None
    print(json.dumps({key: row[key] for key in ('location','master_session','run_id','message_id','_time','temperature_c','irradiation_w_m2','mode','condition')}, ensure_ascii=True))
    print('PASS: echte MQTT-Nachricht des Wettersimulators stimmt mit genau einem InfluxDB-Punkt überein.')
    if options.reject_first_write:
        print('PASS: Dieselbe Nachricht wurde nach Worker-Neustart ohne laufenden Wettersimulator genau einmal gespeichert.')
    if options.restart_influx:
        terminate(publisher)
        terminate(probe)
        mounts_format = '{{range .Mounts}}{{if eq .Type "volume"}}{{println .Destination .Name}}{{end}}{{end}}'
        mounts = docker('inspect', '--format', mounts_format, db)
        assert '/var/lib/influxdb2 ' in mounts, mounts
        docker('restart', '--time', '5', db)
        assert docker('inspect', '--format', mounts_format, db) == mounts
        port = int(docker('port', db, '8086/tcp').rsplit(':', 1)[1])
        after_restart = eventually(lambda: query(f'http://127.0.0.1:{port}', sample))
        assert after_restart == rows, (rows, after_restart)
        print('PASS: Identischer Messpunkt nach InfluxDB-Neustart mit demselben Datenvolume, ohne schreibenden Worker.')
except Exception:
    for path in logs:
        print(f'{path.name}:\n' + path.read_text(encoding='utf-8', errors='replace').replace(password, '[Passwort]')
              .replace(token, '[Token]').replace(rejected_token, '[Ungültiger Token]')[-2500:])
    raise
finally:
    for process in reversed(processes):
        terminate(process)
    for name, auto_remove in reversed(containers):
        docker('stop', '--time', '4', name)
        if not auto_remove:
            docker('rm', '--volumes', name)