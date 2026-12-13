"""Isolierter LB05-Rauchtest mit den echten Engine- und Broker-Prozessen."""
import argparse
import csv
import html
import io
import json
import os
import secrets
import socket
import struct
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid
from pathlib import Path

ROOT = Path.cwd()
parser = argparse.ArgumentParser(description="Isolierter Wetter-Pilot; aus dem Repository-Hauptordner starten.")
parser.add_argument("--log-dir", required=True, type=Path, help="Eigener Ordner für lokale Prüfprotokolle")
parser.add_argument("--reject-first-write", action="store_true", help="Schreibablehnung und Wiederzustellung nach Worker-Neustart nachweisen")
parser.add_argument("--restart-influx", action="store_true", help="Punkt nach InfluxDB-Neustart mit demselben Volume lesen")
parser.add_argument("--pv", action="store_true", help="PV über Modbus und Gateway mit zwei Master-Sitzungen prüfen")
parser.add_argument("--devices-api", action="store_true", help="Alle vier Geräte bis InfluxDB, JSON-API und Swagger prüfen")
parser.add_argument("--devices-browser", type=Path, help="Optionaler Edge-Pfad für Swagger-Screenshots")
parser.add_argument("--weather-export", action="store_true", help="Den lesenden Leitstandexport gegen echte Wetterdaten prüfen")
parser.add_argument("--pv-history", action="store_true", help="Mit --pv: PV-Historie und Export im Leitstand prüfen")
parser.add_argument("--pv-history-browser", type=Path, help="Optionaler Edge-Pfad für die interaktive PV-Prüfung mit Node.js")
options = parser.parse_args()
if options.devices_browser and not options.devices_api:
    parser.error("--devices-browser benötigt --devices-api")
if options.devices_api and (options.pv or options.weather_export or options.reject_first_write or options.restart_influx):
    parser.error("--devices-api separat ausführen")
if options.pv_history_browser and not options.pv_history:
    parser.error("--pv-history-browser benötigt --pv-history")
if options.pv_history and not options.pv:
    parser.error("--pv-history benötigt --pv")
if options.pv and (options.reject_first_write or options.restart_influx or options.weather_export):
    parser.error("--pv separat ausführen")
log_dir = options.log_dir.resolve()
log_dir.mkdir(parents=True, exist_ok=True)
WORKER = ROOT / 'src/TelemetryPersistence/bin/Debug/net10.0/TelemetryPersistence.dll'
MASTER = ROOT / 'src/SimulationMaster/bin/Debug/net10.0/SimulationMaster.dll'
WEATHER = ROOT / 'src/WeatherSimulator/bin/Debug/net10.0/WeatherSimulator.dll'
PV = ROOT / 'src/Devices/PvSimulator/bin/Debug/net10.0/PvSimulator.dll'
GATEWAY = ROOT / 'src/ModbusRabbitGateway/bin/Debug/net10.0/ModbusRabbitGateway.dll'
WEB = ROOT / 'src/EnergyTwin.Web/bin/Debug/net10.0/EnergyTwin.Web.dll'

def check_artifact(path):
    if not path.is_file():
        raise AssertionError(f'Erwartetes ausführbares Artefakt fehlt: {path.name}')

for artifact in (WORKER, MASTER, *((PV, GATEWAY) if options.pv else (WEATHER,))):
    check_artifact(artifact)
if options.weather_export or options.pv_history:
    check_artifact(WEB)

suffix = uuid.uuid4().hex[:8]
broker = f'lb05-mqtt-{suffix}'
db = f'lb05-influx-{suffix}'
bucket = f'lb05-test-{suffix}'
password = secrets.token_hex(16)
token = secrets.token_hex(32)
rejected_token = secrets.token_hex(32)
export_tokens = []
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


def query(base, sample, measurement='weather', tag='location', source='salzburg', match_message=True):
    uid = uuid.UUID(sample['masterSession']).hex
    flux = (f'from(bucket: {json.dumps(bucket)}) |> range(start: 2020-03-20T05:00:00Z, stop: 2020-03-23T00:00:00Z) '
            f'|> filter(fn: (r) => r._measurement == "{measurement}" and r.{tag} == "{source}" and '
            f'r.master_session == "{uid}" and r.run_id == "{sample["runId"]}") '
            '|> pivot(rowKey: ["_time"], columnKey: ["_field"], valueColumn: "_value")')
    raw = http(base + '/api/v2/query?org=' + org, json.dumps({'query': flux, 'dialect': {'annotations': [], 'header': True}}).encode())
    return [row for row in csv.DictReader(io.StringIO(raw)) if row.get('message_id') and
            (not match_message or row['message_id'] == sample['messageId'])]

def weather_changes(bp, base, sample, worker, worker_args):
    topic = f"energytwin/weather/{sample['location']}/measurements"
    temperature = next(metric['value'] for metric in sample['measurements'] if metric['key'] == 'temperature_c')
    publisher_id = uuid.uuid4().hex

    def publish(sequence, delta):
        message = json.loads(json.dumps(sample))
        message.update(messageId=f'{publisher_id}:{sequence}', seq=sequence)
        next(metric for metric in message['measurements'] if metric['key'] == 'temperature_c')['value'] = temperature + delta
        with socket.create_connection(('127.0.0.1', bp), timeout=5) as conn, conn.makefile('rb') as stream:
            send(conn, 0x10, text('MQTT') + b'\x04\xc2\x00\x1e' + text(f'{publisher_id}-probe') + text('probe') + text(password))
            assert packet(stream) == (0x20, b'\x00\x00')
            send(conn, 0x32, text(topic) + b'\x00\x01' + json.dumps(message).encode())
            assert packet(stream) == (0x40, b'\x00\x01')
        return message

    publish(1, 0)
    changed = publish(2, 1)
    first, = eventually(lambda: query(base, changed, 'weather_changes', source=sample['location']))
    assert json.loads(first['changes']) == {'temperature_c': {'oldValue': temperature, 'newValue': temperature + 1}}
    eventually(lambda: any(changed['messageId'] in path.read_text(encoding='utf-8')
                           for path in (log_dir / 'checkpoints').glob('*/*.json')), seconds=10)
    terminate(worker)
    _, log = spawn(WORKER, *worker_args)
    eventually(lambda: 'Telemetrie-Abos bereit' in log.read_text(encoding='utf-8'))
    publish(2, 1)  # Identische Nachricht nach Prozessneustart.
    publish(1, 0)  # Auch ein bereits gesehener unveränderter Stand bleibt ignoriert.
    reverted = publish(3, 0)
    second, = eventually(lambda: query(base, reverted, 'weather_changes', source=sample['location']))
    assert json.loads(second['changes']) == {'temperature_c': {'oldValue': temperature + 1, 'newValue': temperature}}
    assert first['event_id'] != second['event_id']
    assert {event['event_id'] for event in query(base, sample, 'weather_changes', source=sample['location'], match_message=False)} == {first['event_id'], second['event_id']}
    points = query(base, sample, source=sample['location'], match_message=False)
    assert [point['message_id'] for point in points if exact_utc(point['_time']) == exact_utc(first['_time'])] == [sample['messageId']]
    print('PASS: Zwei Wetteränderungen zur selben Modellzeit nach MQTT-Wiederholung und Worker-Neustart, kein zusätzlicher Messpunkt.')
    return first, second


def weather_export(base, broker_port, sample, row, events):
    target_bucket = next(item for item in json.loads(http(base + '/api/v2/buckets?org=' + org))['buckets']
                         if item['name'] == bucket)
    permission = {'action': 'read', 'resource': {'type': 'buckets', 'id': target_bucket['id']}}
    auth = json.loads(http(base + '/api/v2/authorizations', json.dumps({
        'orgID': target_bucket['orgID'], 'permissions': [permission], 'description': 'Isolierter Wetterexport'}).encode()))
    export_tokens.append(auth['token'])
    assert len(auth['permissions']) == 1 and auth['permissions'][0]['action'] == 'read'
    assert auth['permissions'][0]['resource']['id'] == target_bucket['id']

    def start_web(read_token):
        port = free_port()
        process, web_log = spawn(WEB, '--contentRoot', str(ROOT / 'src/EnergyTwin.Web'), '--Web:Port', str(port),
                                 '--Mqtt:Port', str(broker_port), '--Instances:File', str(log_dir / f'{suffix}-instances.json'),
                                 '--WeatherExport:Url', base, '--WeatherExport:Organization', org, '--WeatherExport:Bucket', bucket,
                                 extra={'ENERGYTWIN_WEATHER_EXPORT_TOKEN': read_token, 'ENERGYTWIN_INFLUX_TOKEN': '',
                                        'ASPNETCORE_ENVIRONMENT': 'Development'})
        eventually(lambda: 'Now listening on' in web_log.read_text(encoding='utf-8'), seconds=20)
        return port, process

    web_port, web_process = start_web(auth['token'])
    sid = f"{uuid.UUID(sample['masterSession']).hex}:{sample['runId']}"

    def get_json(path, expected=200):
        try:
            with urllib.request.urlopen(f'http://127.0.0.1:{web_port}' + path, timeout=10) as response:
                assert response.status == expected
                return json.load(response)
        except urllib.error.HTTPError as error:
            assert error.code == expected, (error.code, path)
            assert error.headers.get_content_type() == 'application/problem+json'

    weather_path = f'/api/v1/simulations/{sid}/weather'
    weather_query = '?location=' + sample['location']
    sources = get_json('/api/v1/simulations/weather')
    assert any(item['simulationId'] == sid and item['location'] == sample['location'] for item in sources)
    assert f'/api/v1/simulations/{{simulationId}}/weather' in get_json('/swagger/v1/swagger.json')['paths']
    get_json(weather_path, 400)
    get_json(weather_path + weather_query + '&limit=1001', 400)
    get_json(weather_path + weather_query + '&fromUtc=gestern', 400)
    assert not get_json(weather_path + '?location=unbekannt')

    def get(simulation=sid, expected=200, **filters):
        url = f'http://127.0.0.1:{web_port}/api/v1/simulations/{simulation}/weather/export?' + urllib.parse.urlencode(filters)
        try:
            response = urllib.request.urlopen(url, timeout=10)
        except urllib.error.HTTPError as error:
            response = error
        with response:
            assert response.status == expected, f'Wetterexport: HTTP {response.status}, erwartet {expected}.'
            if expected != 200:
                assert response.headers.get_content_type() == 'application/problem+json'
                return []
            assert response.headers.get_content_type() == 'application/x-ndjson'
            assert response.headers.get('Cache-Control') == 'no-store'
            assert response.headers.get('Content-Disposition', '').startswith('attachment;')
            return [json.loads(line) for line in response if line.strip()]

    data = get()
    exported, = [point for point in data if point['messageId'] == sample['messageId']]
    assert exported['location'] == sample['location'] and exported['runId'] == sample['runId']
    assert exported['masterSession'] == uuid.UUID(sample['masterSession']).hex
    assert exact_utc(exported['simTimeUtc']) == exact_utc(row['_time'])
    assert exact_utc(exported['modelTimeUtc']) == exact_utc(row['model_hour_utc'].replace('+00:00', 'Z'))
    assert exported['mode'] == row['mode'] and exported['condition'] == row['condition']
    assert exported['temperatureC'] == float(row['temperature_c']) and exported['irradiationWm2'] == float(row['irradiation_w_m2'])
    assert exported['seq'] == sample['seq']
    assert get_json(weather_path + weather_query + '&limit=1&fromUtc=' + exported['simTimeUtc']) == [exported]
    assert exported not in get_json(weather_path + weather_query + '&toUtc=' + exported['simTimeUtc'])
    assert {point['eventId'] for point in data if point.get('kind') == 'change'} == {event['event_id'] for event in events}
    for event in events:
        item, = [point for point in data if point.get('eventId') == event['event_id']]
        assert item['changes'] == json.loads(event['changes']) and item['messageId'] == event['message_id']
        assert item['location'] == sample['location'] and exact_utc(item['simTimeUtc']) == exact_utc(row['_time'])
        assert item in get(location=sample['location'], **{'from': item['simTimeUtc']})
        assert item not in get(to=item['simTimeUtc'])
    assert exported in get(location=sample['location'], **{'from': exported['simTimeUtc']})
    assert exported not in get(to=exported['simTimeUtc'])
    assert not get(location='anderer-standort')
    assert not get(simulation=f'{uuid.uuid4().hex}:1')
    get(simulation='ungueltig', expected=400)
    get(location='Salzburg', expected=400)
    get(expected=400, **{'from': '2020-03-20T13:00:00Z', 'to': '2020-03-20T12:00:00Z'})
    terminate(web_process)
    web_port, web_process = start_web('')
    get(expected=503)
    get_json(weather_path + weather_query, 503)
    terminate(web_process)
    web_port, web_process = start_web(rejected_token)
    get(expected=502)
    get_json(weather_path + weather_query, 502)
    print('PASS: Wetter-JSON, Standortsuche, Swagger, Zeitgrenzen und Fehlerstatus geprüft.')
    print('PASS: Wetterexport mit Lesetoken, Lauf- und Standortfilter, exakter UTC-Zeit und exklusiver Obergrenze.')
    print('PASS: Fehlende Konfiguration und abgelehntes Lesetoken liefern Fehler statt eines leeren Downloads.')


def observe_pv(stream, accepts, reason='paused'):
    deadline = time.monotonic() + 15
    while time.monotonic() < deadline:
        kind, payload = packet(stream)
        assert kind & 0xF0 == 0x30
        length = int.from_bytes(payload[:2], 'big')
        sample = json.loads(payload[2 + length:])
        if sample['qualityReason'] == reason:
            assert sample.get('masterSession'), 'PV-Nachricht enthält keine Master-Sitzung.'
            assert sample.get('pvSessionId') and sample.get('messageId'), sample
            if accepts(sample):
                return sample
    raise AssertionError(f'Kein eindeutiger PV-Stand mit Status {reason} empfangen.')

def pv_value(sample, key):
    return next(m for m in sample['measurements'] if m['key'] == key)


def diagnosis_page(broker_port, log_file):
    port = free_port()
    process, web_log = spawn(WEB, '--contentRoot', str(ROOT / 'src/EnergyTwin.Web'), '--Web:Port', str(port),
                             '--Mqtt:Port', str(broker_port), '--Instances:File', str(log_dir / f'{suffix}-instances.json'),
                             '--Telemetry:OperationsLog', str(log_file), extra={'ENERGYTWIN_INFLUX_TOKEN': ''})
    try:
        eventually(lambda: 'Now listening on' in web_log.read_text(encoding='utf-8'), seconds=20)
        with urllib.request.urlopen(f'http://127.0.0.1:{port}/fehlerdiagnose', timeout=10) as response:
            return html.unescape(response.read().decode())
    finally:
        terminate(process)

def pv_history(base, broker_port, sample, previous, first, event):
    target = next(item for item in json.loads(http(base + '/api/v2/buckets?org=' + org))['buckets'] if item['name'] == bucket)
    permission = {'action': 'read', 'resource': {'type': 'buckets', 'id': target['id']}}
    auth = json.loads(http(base + '/api/v2/authorizations', json.dumps({
        'orgID': target['orgID'], 'permissions': [permission], 'description': 'Isolierte PV-Historie'}).encode()))
    assert len(auth['permissions']) == 1 and auth['permissions'][0]['action'] == 'read'
    assert auth['permissions'][0]['resource']['id'] == target['id']

    def start_web(read_token):
        port = free_port()
        process, web_log = spawn(WEB, '--contentRoot', str(ROOT / 'src/EnergyTwin.Web'), '--Web:Port', str(port),
                                 '--Mqtt:Port', str(broker_port), '--Instances:File', str(log_dir / f'{suffix}-instances.json'),
                                 '--PvHistory:Url', base, '--PvHistory:Organization', org, '--PvHistory:Bucket', bucket,
                                 extra={'ENERGYTWIN_PV_HISTORY_TOKEN': read_token, 'ENERGYTWIN_INFLUX_TOKEN': '',
                                        'ASPNETCORE_ENVIRONMENT': 'Development'})
        eventually(lambda: 'Now listening on' in web_log.read_text(encoding='utf-8'), seconds=20)
        return f'http://127.0.0.1:{port}', process

    web, process = start_web(auth['token'])
    sid = f"{uuid.UUID(sample['masterSession']).hex}:{sample['runId']}"

    def get(simulation=sid, expected=200, **filters):
        path = f'/api/v1/simulations/{simulation}/pv/export?' + urllib.parse.urlencode(filters)
        try:
            response = urllib.request.urlopen(web + path, timeout=15)
        except urllib.error.HTTPError as error:
            response = error
        with response:
            assert response.status == expected, f'PV-Export: HTTP {response.status}, erwartet {expected}.'
            if expected != 200:
                assert response.headers.get_content_type() == 'application/problem+json'
                return []
            assert response.headers.get_content_type() == 'application/x-ndjson'
            assert response.headers.get('Content-Disposition', '').startswith('attachment;')
            return [json.loads(line) for line in response if line.strip()]

    exported, = [point for point in get() if point['messageId'] == sample['messageId']]
    assert exported['deviceId'] == sample['deviceId'] and exported['runId'] == sample['runId']
    assert exported['masterSession'] == uuid.UUID(sample['masterSession']).hex
    assert exported['pvSessionId'] == uuid.UUID(sample['pvSessionId']).hex
    assert exact_utc(exported['simTimeUtc']) == exact_utc(sample['simTime'] + 'Z')
    for key in ('wirkleistung', 'abschnittsenergie', 'leistungsbegrenzung'):
        assert exported['values'][key] == pv_value(sample, key)['value']
    assert exported in get(deviceId=sample['deviceId'], **{'from': exported['simTimeUtc']})
    assert exported not in get(to=exported['simTimeUtc'])
    assert not get(deviceId='PV-99') and not get(simulation=f'{uuid.uuid4().hex}:1')
    assert not any(point['messageId'] == previous['messageId'] for point in get())
    event_run = f"{uuid.UUID(first['masterSession']).hex}:{first['runId']}"
    points = get(simulation=event_run)
    assert {point['messageId'] for point in points if point.get('kind') != 'change'} == {first['messageId']}
    item, = [point for point in points if point.get('kind') == 'change']
    assert item['eventId'] == event['event_id'] and item['changes'] == json.loads(event['changes'])
    assert item['deviceId'] == sample['deviceId'] and exact_utc(item['simTimeUtc']) == exact_utc(event['_time'])
    assert item in get(simulation=event_run, **{'from': item['simTimeUtc']})
    assert item not in get(simulation=event_run, to=item['simTimeUtc'])
    assert not get(simulation=event_run, deviceId='PV-99')
    assert not any(point.get('kind') == 'change' for point in get())
    get(simulation='ungueltig', expected=400)
    get(deviceId='PV/71', expected=400)
    get(expected=400, **{'from': '2020-03-20T13:00:00Z', 'to': '2020-03-20T12:00:00Z'})
    with urllib.request.urlopen(web + '/module/PV-01', timeout=15) as page:
        assert 'id="pv-history"' in page.read().decode()
    if options.pv_history_browser:
        browser = subprocess.run(['node', str(Path(__file__).with_name('pv-browser-check.mjs')), str(options.pv_history_browser.resolve()),
                                  web, sid, str(log_dir), exported['simTimeUtc']], timeout=100, capture_output=True,
                                 encoding='utf-8', creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
        assert browser.returncode == 0 and 'PASS: Edge:' in browser.stdout, browser.stdout + browser.stderr
        print(browser.stdout.strip())
    terminate(process)
    web, process = start_web('')
    get(expected=503)
    terminate(process)
    web, process = start_web(rejected_token)
    get(expected=502)
    print('PASS: PV-Export mit Lesetoken, Lauftrennung, Gerätefilter und virtuellen Zeitgrenzen; Historienbereich gerendert.')

def set_pv_limit(port, limit):
    request = struct.pack('>HHHBBHHBf', 1, 0, 11, 1, 16, 20, 2, 4, limit)
    with socket.create_connection(('127.0.0.1', port), timeout=3) as client, client.makefile('rb') as reply:
        client.sendall(request)
        assert reply.read(12) == struct.pack('>HHHBBHH', 1, 0, 6, 1, 16, 20, 2)

def pv_path(bp, base, master_port):
    modbus_port = free_port()
    pv_id = 'PV-71'
    master_args = ('--port', str(master_port), '--start', '2020-03-20 12:00')
    old_master, _ = spawn(MASTER, *master_args)
    csv_dir = log_dir / ('pv-csv-' + suffix)
    csv_dir.mkdir()
    gateway_env = csv_dir / 'empty.env'
    gateway_env.touch(exist_ok=False)
    pv_args = ('--id', pv_id, '--seed', '41', '--master', f'127.0.0.1:{master_port}', '--weather', 'off',
               '--modbus-port', str(modbus_port), '--output', str(csv_dir))
    pv, _ = spawn(PV, *pv_args)
    with socket.create_connection(('127.0.0.1', bp), timeout=12) as observer, observer.makefile('rb') as stream:
        send(observer, 0x10, text('MQTT') + b'\x04\xc2\x00\x1e' + text(f'lb05-pv-observer-{suffix}') + text('probe') + text(password))
        assert packet(stream) == (0x20, b'\x00\x00')
        send(observer, 0x82, b'\x00\x01' + text(f'energytwin/devices/{pv_id}/measurements') + b'\x00')
        assert packet(stream)[0] == 0x90
        spawn(GATEWAY, '--device', f'{pv_id}=127.0.0.1:{modbus_port}', '--broker', f'127.0.0.1:{bp}',
              '--gateway-id', f'GW-{suffix}', '--interval', '0.5', '--env-file', str(gateway_env))
        first = observe_pv(stream, lambda _: True)
        repeat = observe_pv(stream, lambda _: True)
        assert repeat['messageId'] == first['messageId'] and repeat['publishSeq'] > first['publishSeq']
        set_pv_limit(modbus_port, 55)
        changed = observe_pv(stream, lambda sample: pv_value(sample, 'leistungsbegrenzung')['value'] == 55)
        assert changed['masterSession'] == first['masterSession'] and changed['simTimeEpoch'] == first['simTimeEpoch']
        assert changed['messageId'] != first['messageId']
        event_rows = eventually(lambda: query(base, changed, 'pv_changes', 'device_id', pv_id), seconds=8)
        event, = event_rows
        assert json.loads(event['changes'])['leistungsbegrenzung'] == {'oldValue': 100, 'newValue': 55}
        assert exact_utc(event['_time']) == exact_utc(first['simTime'] + 'Z')
        terminate(old_master)
        paused_master, _ = spawn(MASTER, *master_args)
        second = observe_pv(stream, lambda sample: sample['masterSession'] != first['masterSession'])
        terminate(pv)
        spawn(PV, *pv_args)
        restarted_pv = observe_pv(stream, lambda sample: sample['pvSessionId'] != second['pvSessionId'])
        terminate(paused_master)
        spawn(MASTER, *master_args, '--speed', '120', '--autostart')
        generating = observe_pv(stream, lambda sample: sample['masterSession'] != second['masterSession'] and
                               pv_value(sample, 'abschnittsenergie')['value'] > 0, reason='running')
    assert first['runId'] == second['runId'] == 1 and first['simTimeEpoch'] == second['simTimeEpoch']
    assert first['pvSessionId'] == second['pvSessionId'] and first['messageId'] != second['messageId']
    assert restarted_pv['masterSession'] == second['masterSession'] and restarted_pv['runId'] == second['runId']
    assert generating['pvSessionId'] == restarted_pv['pvSessionId']
    for sample in (first, second, restarted_pv, generating):
        master = uuid.UUID(sample['masterSession']).hex
        process = uuid.UUID(sample['pvSessionId']).hex
        assert sample['messageId'].startswith(f"{pv_id}:{master}:{sample['runId']}:{sample['simTimeEpoch']}:")
        assert sample['messageId'].endswith(f":{process}")
        rows = eventually(lambda: query(base, sample, 'pv', 'device_id', pv_id), seconds=20)
        assert len(rows) == 1, rows
        row = rows[0]
        power = pv_value(sample, 'wirkleistung')
        limit = pv_value(sample, 'leistungsbegrenzung')
        energy = pv_value(sample, 'abschnittsenergie')
        assert power['unit'] == 'kW' and float(row['wirkleistung']) == power['value']
        assert float(row['leistungsbegrenzung']) == limit['value']
        assert energy['unit'] == 'kWh' and float(row['abschnittsenergie']) == energy['value']
        assert energy['value'] > 0 if sample is generating else energy['value'] == 0
        assert row['quality'] == 'good' and row['pv_session'] == process
        assert exact_utc(row['_time']) == exact_utc(sample['simTime'] + 'Z')
        print(json.dumps({key: row[key] for key in ('device_id', 'master_session', 'run_id', 'pv_session', '_time', 'wirkleistung', 'leistungsbegrenzung', 'abschnittsenergie')}, ensure_ascii=True))
    for pair in ((first,), (second, restarted_pv)):
        rows = query(base, pair[0], 'pv', 'device_id', pv_id, match_message=False)
        assert sorted(row['message_id'] for row in rows) == sorted(sample['messageId'] for sample in pair)
    print('PASS: Wiederholung, Pause ohne zusätzlichen Messpunkt, Master- und PV-Neustart bei gleicher Modellzeit geprüft.')
    if options.pv_history:
        pv_history(base, bp, generating, restarted_pv, first, event)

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
    operations_file = log_dir / f'{suffix}-operations.json'
    worker_args = ('--Mqtt:Port', str(bp), '--Mqtt:ClientId', client_id, '--Mqtt:EnvFile', 'nicht-vorhanden.env',
                   '--Influx:Url', base, '--Influx:Organization', org, '--Influx:Bucket', bucket,
                   '--Influx:CheckpointDirectory', str(log_dir / 'checkpoints'), '--Telemetry:OperationsLog', str(operations_file))
    worker_env = {'ENERGYTWIN_INFLUX_TOKEN': rejected_token} if options.reject_first_write else None
    probe, worker_log = spawn(WORKER, *worker_args, extra=worker_env)
    eventually(lambda: 'Telemetrie-Abos bereit' in worker_log.read_text(encoding='utf-8'))
    master_port = free_port()
    if options.devices_api:
        from devices_probe import run
        import sys
        run(sys.modules[__name__], bp, base, master_port)
        raise SystemExit(0)
    if options.pv:
        pv_path(bp, base, master_port)
        raise SystemExit(0)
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
    if options.weather_export:
        terminate(publisher)
    if options.reject_first_write:
        assert probe.wait(timeout=12) == 1, 'Worker beendet die Verarbeitung nach abgelehntem Schreiben nicht.'
        terminate(publisher)
        failure = worker_log.read_text(encoding='utf-8')
        assert 'ohne Quittierung' in failure and 'HTTP 401' in failure, failure
        assert not query(base, sample), 'Der abgelehnte Punkt ist bereits gespeichert.'
        page = diagnosis_page(bp, operations_file)
        assert 'Datenspeicherung' in page and 'HTTP 401' in page and 'Schreiben wieder möglich' not in page

        def queued():
            rows = docker('exec', broker, 'rabbitmqctl', '-q', 'list_queues', 'name', 'messages_ready')
            return next((int(name_and_count[-1]) for row in rows.splitlines()
                         if len(name_and_count := row.split()) == 2 and client_id in name_and_count[0]
                         and name_and_count[-1].isdigit() and int(name_and_count[-1]) > 0), 0)

        ready = eventually(queued, seconds=15)
        print(f'PASS: InfluxDB lehnt mit HTTP 401 ab; Worker beendet sich ohne Quittierung, Broker hält {ready} Nachricht(en) bereit.')
        retry, _ = spawn(WORKER, *worker_args, extra=worker_env)
        assert retry.wait(timeout=12) == 1, 'Wiederholte Schreibablehnung wurde nicht ausgelöst.'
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
    if options.weather_export:
        events = weather_changes(bp, base, sample, probe, worker_args)
        weather_export(base, bp, sample, row, events)
    if options.reject_first_write:
        print('PASS: Dieselbe Nachricht wurde nach Worker-Neustart ohne laufenden Wettersimulator genau einmal gespeichert.')
        page = diagnosis_page(bp, operations_file)
        assert page.count('HTTP 401') == 1 and '2 Versuche' in page and 'Schreiben wieder möglich' in page
        assert token not in page and rejected_token not in page
        print('PASS: Datenspeicherung zeigt zusammengefasste Ablehnungen und Wiederanlauf nach Neustart des Leitstands.')
    if options.restart_influx:
        terminate(publisher)
        terminate(probe)
        mounts_format = '{{range .Mounts}}{{if eq .Type "volume"}}{{println .Destination .Name}}{{end}}{{end}}'
        mounts = docker('inspect', '--format', mounts_format, db)
        assert '/var/lib/influxdb2 ' in mounts, mounts
        docker('stop', '--time', '5', db)
        if options.reject_first_write:
            offline = diagnosis_page(bp, operations_file)
            assert 'HTTP 401' in offline and 'Schreiben wieder möglich' in offline
            print('PASS: Betriebslog bleibt bei gestoppter InfluxDB lesbar.')
            invalid_log = log_dir / f'{suffix}-operations-invalid.json'
            invalid_log.write_text('{', encoding='utf-8')
            assert 'Betriebslog ist derzeit nicht lesbar' in diagnosis_page(bp, invalid_log)
        docker('start', db)
        assert docker('inspect', '--format', mounts_format, db) == mounts
        port = int(docker('port', db, '8086/tcp').rsplit(':', 1)[1])
        after_restart = eventually(lambda: query(f'http://127.0.0.1:{port}', sample))
        assert after_restart == rows, (rows, after_restart)
        print('PASS: Identischer Messpunkt nach InfluxDB-Neustart mit demselben Datenvolume, ohne schreibenden Worker.')
except Exception:
    for path in logs:
        text_log = path.read_text(encoding='utf-8', errors='replace')
        for secret in (password, token, rejected_token, *export_tokens):
            text_log = text_log.replace(secret, '[Zugangsdaten]')
        print(f'{path.name}:\n' + text_log[-2500:])
    raise
finally:
    for process in reversed(processes):
        terminate(process)
    for name, auto_remove in reversed(containers):
        docker('stop', '--time', '4', name)
        if not auto_remove:
            docker('rm', '--volumes', name)