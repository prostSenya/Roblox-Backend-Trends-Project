#!/usr/bin/env python3
"""Apply or roll back the reviewed CPU guardrail on the owned 2-vCPU VPS."""

import argparse
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import uuid


INSTALL_STATE = Path('/var/lib/roblox-trends-setup/state.json')
GUARDRAIL_STATE = Path('/var/lib/roblox-trends-setup/resource-guardrail.json')
CGROUP_ROOT = Path('/sys/fs/cgroup')
SLICE_PATH = Path('/etc/systemd/system/roblox-trends.slice')
API_UNIT = Path('/etc/systemd/system/roblox-trends-api.service')
WORKER_UNIT = Path('/etc/systemd/system/roblox-trends-worker@.service')
API_DROP_IN = Path('/etc/systemd/system/roblox-trends-api.service.d/20-resource-guardrail.conf')
WORKER_DROP_IN = Path('/etc/systemd/system/roblox-trends-worker@.service.d/20-resource-guardrail.conf')
CONTAINER = 'roblox-trends-postgres'
INSTALLATION_LABEL = 'com.roblox-trends.installation'
POSTGRES_CPUS = '0.20'
POSTGRES_NANO_CPUS = 200_000_000
EXPECTED_CPU_COUNT = 2
API_SERVICE = 'roblox-trends-api.service'
WORKER_SERVICE = re.compile(r'roblox-trends-worker@[A-Za-z0-9_.@:-]+\.service')
SLICE_CONTENT = """[Unit]
Description=Roblox Trends aggregate application CPU budget

[Slice]
CPUAccounting=true
CPUQuota=60%
"""
DROP_IN_CONTENT = """[Service]
Slice=roblox-trends.slice
"""
MANAGED_FILES = {
    SLICE_PATH: SLICE_CONTENT,
    API_DROP_IN: DROP_IN_CONTENT,
    WORKER_DROP_IN: DROP_IN_CONTENT,
}


def run(arguments):
    result = subprocess.run([str(argument) for argument in arguments], capture_output=True, text=True)
    if result.returncode:
        detail = (result.stderr or result.stdout or '').strip()[-1600:]
        raise RuntimeError(f'{Path(str(arguments[0])).name} failed with exit {result.returncode}: {detail}')
    return (result.stdout or '').strip()


def atomic_write(path, content, mode):
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + '.new-' + uuid.uuid4().hex)
    descriptor = os.open(temporary, os.O_WRONLY | os.O_CREAT | os.O_EXCL, mode)
    with os.fdopen(descriptor, 'w', encoding='utf-8', newline='\n') as output:
        output.write(content)
        output.flush()
        os.fsync(output.fileno())
    os.chmod(temporary, mode)
    os.replace(temporary, path)


def read_secure_json(path):
    if path.is_symlink() or not path.is_file():
        raise RuntimeError(f'Required owned state is missing: {path}')
    stat = path.stat()
    if stat.st_uid != 0 or stat.st_mode & 0o077:
        raise RuntimeError(f'Owned state must be root-owned mode 0600: {path}')
    return json.loads(path.read_text(encoding='utf-8'))


def installation_state():
    state = read_secure_json(INSTALL_STATE)
    if state.get('format') != 1 or not re.fullmatch(r'[a-f0-9]{32}', state.get('installation', '')):
        raise RuntimeError('Unrecognized installation state; no resource limit was changed.')
    return state


def inspect_container():
    value = json.loads(run(['docker', 'container', 'inspect', CONTAINER]))
    if len(value) != 1:
        raise RuntimeError('Unexpected PostgreSQL inspection result.')
    return value[0]


def validate_environment(state):
    if os.geteuid() != 0:
        raise RuntimeError('Run this guardrail updater as root on the VPS.')
    online_cpu_count = len(os.sched_getaffinity(0)) if hasattr(os, 'sched_getaffinity') else os.cpu_count()
    if online_cpu_count != EXPECTED_CPU_COUNT:
        raise RuntimeError(f'Guardrail is calibrated for exactly {EXPECTED_CPU_COUNT} online CPUs; nothing was changed.')
    for executable in ('docker', 'systemctl', 'systemd-analyze'):
        if shutil.which(executable) is None:
            raise RuntimeError('Required VPS tool is missing: ' + executable)
    controllers = CGROUP_ROOT / 'cgroup.controllers'
    if not controllers.is_file() or 'cpu' not in controllers.read_text(encoding='utf-8').split():
        raise RuntimeError('The cgroup v2 CPU controller is unavailable; nothing was changed.')
    container = inspect_container()
    labels = container.get('Config', {}).get('Labels', {}) or {}
    if labels.get(INSTALLATION_LABEL) != state['installation']:
        raise RuntimeError('PostgreSQL container is not owned by this installation; nothing was changed.')
    return container


def service_is_active(name):
    result = subprocess.run(['systemctl', 'is-active', '--quiet', name],
                            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    return result.returncode == 0


def active_services():
    services = [API_SERVICE] if service_is_active(API_SERVICE) else []
    output = run(['systemctl', 'list-units', '--type=service', '--state=active', '--no-legend',
                  '--plain', '--no-pager', 'roblox-trends-worker@*.service'])
    for line in output.splitlines():
        name = line.split(maxsplit=1)[0] if line.strip() else ''
        if WORKER_SERVICE.fullmatch(name) is None:
            raise RuntimeError('Unexpected active worker unit name: ' + name)
        services.append(name)
    return sorted(set(services))


def save_guardrail_state(state):
    atomic_write(GUARDRAIL_STATE, json.dumps(state, indent=2, sort_keys=True) + '\n', 0o600)


def inspect_existing_files():
    result = {}
    for path, expected in MANAGED_FILES.items():
        if path.is_symlink():
            raise RuntimeError(f'Refusing managed symlink: {path}')
        if path.exists():
            if not path.is_file() or path.read_text(encoding='utf-8') != expected:
                raise RuntimeError(f'Existing resource policy is not owned by this updater: {path}')
            result[str(path)] = True
        else:
            result[str(path)] = False
    return result


def install_files():
    for path, content in MANAGED_FILES.items():
        atomic_write(path, content, 0o644)
    run(['systemd-analyze', 'verify', SLICE_PATH,
         API_UNIT, WORKER_UNIT])
    run(['systemctl', 'daemon-reload'])


def restart_services(services):
    if services:
        run(['systemctl', 'restart', *services])


def verify(state, active_services=None):
    container = validate_environment(state)
    for path, expected in MANAGED_FILES.items():
        if path.is_symlink() or not path.is_file() or path.read_text(encoding='utf-8') != expected:
            raise RuntimeError('Resource guardrail file differs: ' + str(path))
    if container.get('HostConfig', {}).get('NanoCpus') != POSTGRES_NANO_CPUS:
        raise RuntimeError('PostgreSQL CPU ceiling is not active.')
    services = list(active_services) if active_services is not None else globals()['active_services']()
    if API_SERVICE not in services:
        raise RuntimeError('API is not active; runtime resource placement cannot be accepted.')
    for name in services:
        if not service_is_active(name):
            raise RuntimeError('Previously active service did not recover after restart: ' + name)
        if run(['systemctl', 'show', name, '--property=Slice', '--value']) != 'roblox-trends.slice':
            raise RuntimeError('Service is outside the resource slice: ' + name)
    control_group = run(['systemctl', 'show', 'roblox-trends.slice', '--property=ControlGroup', '--value'])
    if not control_group.startswith('/') or '..' in Path(control_group).parts:
        raise RuntimeError('Resource slice has no valid cgroup.')
    cpu_max = CGROUP_ROOT / control_group.lstrip('/') / 'cpu.max'
    values = cpu_max.read_text(encoding='utf-8').split() if cpu_max.is_file() else []
    if len(values) != 2 or values[0] == 'max' or int(values[0]) * 100 != int(values[1]) * 60:
        raise RuntimeError('Effective application CPU quota is not 60% of one CPU.')
    print('PASS: application <= 0.60 CPU, PostgreSQL <= 0.20 CPU; backend ceiling is 0.80 CPU (40% of 2 vCPU).')


def rollback(snapshot, *, keep_state=True):
    services_before = active_services()
    run(['docker', 'update', '--cpus', f'{snapshot["originalNanoCpus"] / 1_000_000_000:g}', CONTAINER])
    for path, expected in MANAGED_FILES.items():
        if snapshot['preexistingFiles'].get(str(path)):
            continue
        if path.is_file() and not path.is_symlink() and path.read_text(encoding='utf-8') == expected:
            path.unlink()
            try:
                path.parent.rmdir()
            except OSError:
                pass
    run(['systemctl', 'daemon-reload'])
    services_after = active_services()
    restart_services(sorted(set(snapshot['activeServices']) | set(services_before) | set(services_after)))
    snapshot['status'] = 'rolled_back'
    if keep_state:
        save_guardrail_state(snapshot)


def apply():
    state = installation_state()
    container = validate_environment(state)
    if GUARDRAIL_STATE.exists():
        snapshot = read_secure_json(GUARDRAIL_STATE)
        if snapshot.get('installation') != state['installation']:
            raise RuntimeError('Guardrail state belongs to another installation.')
        current_services = active_services()
        if API_SERVICE not in current_services:
            raise RuntimeError('API is not active; refusing a partial live update.')
        snapshot['activeServices'] = sorted(set(snapshot.get('activeServices', ())) | set(current_services))
        if snapshot.get('status') == 'applied':
            verify(state, snapshot['activeServices'])
            save_guardrail_state(snapshot)
            print('Resource guardrail was already applied; no restart was performed.')
            return
        if snapshot.get('status') not in ('applying', 'rolled_back'):
            raise RuntimeError('Unrecognized guardrail state.')
    else:
        active = active_services()
        if API_SERVICE not in active:
            raise RuntimeError('API is not active; refusing a partial live update.')
        snapshot = {
            'format': 1,
            'installation': state['installation'],
            'status': 'applying',
            'originalNanoCpus': container.get('HostConfig', {}).get('NanoCpus', 0),
            'activeServices': active,
            'preexistingFiles': inspect_existing_files(),
        }
        save_guardrail_state(snapshot)
    snapshot['status'] = 'applying'
    save_guardrail_state(snapshot)
    try:
        install_files()
        run(['docker', 'update', '--cpus', POSTGRES_CPUS, CONTAINER])
        restart_services(snapshot['activeServices'])
        verify(state, snapshot['activeServices'])
    except Exception as error:
        try:
            rollback(snapshot)
        except Exception as rollback_error:
            raise RuntimeError(f'Guardrail failed ({error}); automatic rollback also failed ({rollback_error}).') from error
        raise RuntimeError(f'Guardrail failed and was rolled back: {error}') from error
    snapshot['status'] = 'applied'
    save_guardrail_state(snapshot)


def rollback_command():
    state = installation_state()
    validate_environment(state)
    snapshot = read_secure_json(GUARDRAIL_STATE)
    if snapshot.get('installation') != state['installation'] or snapshot.get('status') != 'applied':
        raise RuntimeError('No applied guardrail owned by this installation.')
    rollback(snapshot)
    print('PASS: resource guardrail rolled back to the captured CPU settings.')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('action', choices=('apply', 'verify', 'rollback'), nargs='?', default='apply')
    args = parser.parse_args()
    if args.action == 'apply':
        apply()
    elif args.action == 'verify':
        state = installation_state()
        snapshot = read_secure_json(GUARDRAIL_STATE)
        if snapshot.get('installation') != state['installation'] or snapshot.get('status') != 'applied':
            raise RuntimeError('Resource guardrail has not been applied.')
        verify(state, snapshot['activeServices'])
    else:
        rollback_command()
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
