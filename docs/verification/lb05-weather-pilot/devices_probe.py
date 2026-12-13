"""Gemeinsamer Modbus-, Persistenz- und API-Rauchtest der vier Pflichtgeräte."""
import json
import socket
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

DEVICES = {
    'PV-71': ('pv', 'PvSimulator', 'abschnittsenergie', 'kWh'),
    'DC-71': ('charger', 'DualPortCharger', 'leistungsgrenze_der_saeule', 'kW'),
    'BAT-71': ('battery', 'BatterySimulator', 'ladezustand_soc', '%'),
    'KH-71': ('cold_room', 'KuehlhausSimulator', 'raumtemperatur', '°C'),
}


def run(p, bp, base, master_port):
    output = p.log_dir / ('devices-csv-' + p.suffix)
    output.mkdir()
    dotenv = output / 'empty.env'
    dotenv.touch()
    p.spawn(p.MASTER, '--port', str(master_port), '--start', '2020-03-20 12:00', '--speed', '60', '--autostart')
    gateway_args = []
    for device, (_, project, _, _) in DEVICES.items():
        port = p.free_port()
        gateway_args.extend(('--device', f'{device}=127.0.0.1:{port}'))
        artifact = p.ROOT / f'src/Devices/{project}/bin/Debug/net10.0/{project}.dll'
        p.check_artifact(artifact)
        output_args = () if project == 'BatterySimulator' else ('--output', str(output))
        p.spawn(artifact, '--id', device, '--master', f'127.0.0.1:{master_port}', '--weather', 'off',
                '--modbus-port', str(port), *output_args)

    samples = {}
    with socket.create_connection(('127.0.0.1', bp), timeout=12) as observer, observer.makefile('rb') as stream:
        p.send(observer, 0x10, p.text('MQTT') + b'\x04\xc2\x00\x1e' + p.text(f'{p.client_id}-observe') + p.text('probe') + p.text(p.password))
        assert p.packet(stream) == (0x20, b'\x00\x00')
        p.send(observer, 0x82, b'\x00\x01' + p.text('energytwin/devices/+/measurements') + b'\x00')
        assert p.packet(stream)[0] == 0x90
        p.spawn(p.GATEWAY, *gateway_args, '--broker', f'127.0.0.1:{bp}', '--gateway-id', f'GW-{p.suffix}',
                '--interval', '0.5', '--env-file', str(dotenv))
        deadline = time.monotonic() + 30
        while len(samples) < len(DEVICES) and time.monotonic() < deadline:
            kind, payload = p.packet(stream)
            if kind & 0xF0 != 0x30:
                continue
            size = int.from_bytes(payload[:2], 'big')
            sample = json.loads(payload[2 + size:])
            device = payload[2:2 + size].decode().split('/')[2]
            if device in DEVICES and sample.get('masterSession') and sample.get('messageId') and sample.get('quality') == 'good':
                samples.setdefault(device, sample)
    assert samples.keys() == DEVICES.keys(), samples.keys()

    checks = {}
    for device, (measurement, _, key, unit) in DEVICES.items():
        sample = samples[device]
        rows = p.eventually(lambda: p.query(base, sample, measurement, 'device_id', device), seconds=20)
        row, = rows
        assert p.exact_utc(row['_time']) == p.exact_utc(sample['simTime'] + 'Z')
        metrics = {entry['key']: entry for entry in sample['measurements']}
        assert metrics[key]['unit'] == unit and float(row[key]) == metrics[key]['value']
        fields = {name: float(row[name]) for name in metrics if row.get(name)}
        assert all(value == metrics[name]['value'] for name, value in fields.items())
        assert row['quality'] == 'good' and row['device_id'] == device
        print(f"PASS Modbus / MQTT / InfluxDB: {device} {row['_time']} {key}={row[key]} {unit}", flush=True)
        checks[device] = (measurement, row, fields)

    target = next(item for item in json.loads(p.http(base + '/api/v2/buckets?org=' + p.org))['buckets'] if item['name'] == p.bucket)
    permission = {'action': 'read', 'resource': {'type': 'buckets', 'id': target['id']}}
    auth = json.loads(p.http(base + '/api/v2/authorizations', json.dumps({
        'orgID': target['orgID'], 'permissions': [permission], 'description': 'Isolierte Geräte-API'}).encode()))
    p.export_tokens.append(auth['token'])
    assert len(auth['permissions']) == 1 and auth['permissions'][0]['action'] == 'read'

    def start_web(read_token):
        port = p.free_port()
        p.spawn(p.WEB, '--contentRoot', str(p.ROOT / 'src/EnergyTwin.Web'), '--Web:Port', str(port),
                '--Mqtt:Port', str(bp), '--Instances:File', str(output / f'instances-{port}.json'),
                '--PvHistory:Url', base, '--PvHistory:Organization', p.org, '--PvHistory:Bucket', p.bucket,
                extra={'ENERGYTWIN_PV_HISTORY_TOKEN': read_token, 'ENERGYTWIN_INFLUX_TOKEN': '', 'ASPNETCORE_ENVIRONMENT': 'Development'})
        web = f'http://127.0.0.1:{port}'
        p.eventually(lambda: p.http(web + '/'), seconds=20)
        return web

    def get(web, path, status=200):
        try:
            with urllib.request.urlopen(web + path, timeout=15) as result:
                assert result.status == status, (path, result.status, status)
                return json.load(result)
        except urllib.error.HTTPError as error:
            assert error.code == status, (path, error.code, error.read().decode()[:200])
            assert error.headers.get_content_type() == 'application/problem+json'

    web = start_web(auth['token'])
    sources = get(web, '/api/v1/simulations')
    evidence = {}
    for device, (measurement, row, fields) in checks.items():
        sid = f"{row['master_session']}:{row['run_id']}"
        assert any(item['simulationId'] == sid and item['deviceId'] == device and item['measurement'] == measurement for item in sources)
        path = f'/api/v1/simulations/{sid}/{measurement}'
        params = dict(deviceId=device, fromUtc=row['_time'], limit=1)
        point, = get(web, path + '?' + urllib.parse.urlencode(params))
        assert point['messageId'] == row['message_id'] and point['quality'] == row['quality']
        assert p.exact_utc(point['simTimeUtc']) == p.exact_utc(row['_time'])
        assert {k: v for k, v in point['values'].items() if v is not None} == fields
        assert get(web, path + '?deviceId=NOT-FOUND') == []
        assert all(item['messageId'] != row['message_id'] for item in
                   get(web, path + '?' + urllib.parse.urlencode(dict(deviceId=device, toUtc=row['_time']))))
        get(web, path + '?deviceId=' + device + '&limit=0', 400)
        get(web, path + '?deviceId=' + device + '&fromUtc=gestern', 400)
        evidence[device] = [measurement, sid, row['_time'], row['message_id']]
        print(f'PASS JSON-API: {measurement} {device}, Messpunkt und Feldwerte stimmen überein.', flush=True)

    for read_token, status in [('', 503), (p.rejected_token, 502)]:
        get(start_web(read_token), path + '?deviceId=' + device, status)
    spec = get(web, '/swagger/v1/swagger.json')
    assert all(f'/api/v1/simulations/{{simulationId}}/{m}' in spec['paths'] for m, *_ in DEVICES.values())
    assert 'Swagger UI' in p.http(web + '/swagger/index.html')
    print('PASS: OpenAPI, Swagger UI, fehlendes und abgelehntes Lesetoken.', flush=True)
    if p.options.devices_browser:
        subprocess.run(['node', str(Path(__file__).with_name('devices-browser-check.mjs')), str(p.options.devices_browser),
                        web, str(p.log_dir), json.dumps(evidence)], check=True, timeout=90)
