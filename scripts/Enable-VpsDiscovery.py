#!/usr/bin/env python3
"""Enable the operator-requested discovery modes in the existing VPS profile."""
import datetime as dt
import json
import os
from pathlib import Path
import shutil
import stat
import tempfile


def replace_private(path, content, metadata):
    descriptor, temporary = tempfile.mkstemp(prefix='.discovery-', dir=path.parent)
    try:
        with os.fdopen(descriptor, 'wb') as stream:
            stream.write(content)
            stream.flush()
            os.fsync(stream.fileno())
        if hasattr(os, 'chown'):
            os.chown(temporary, metadata.st_uid, metadata.st_gid)
        os.chmod(temporary, stat.S_IMODE(metadata.st_mode))
        os.replace(temporary, path)
    finally:
        if os.path.exists(temporary):
            os.unlink(temporary)


def configure(config_root, backup_root):
    changes = []
    for relative in ('api', 'worker/collection-roblox', 'worker/scheduler'):
        path = config_root / relative / 'appsettings.json'
        if path.is_symlink() or not path.is_file():
            raise RuntimeError('Expected an existing regular config: ' + str(path))
        original = path.read_bytes()
        config = json.loads(original)
        if config.get('Roblox', {}).get('SharedBudget', {}).get('Enabled') is not True:
            raise RuntimeError('Shared Roblox request budget must already be enabled.')
        worker = config.setdefault('Worker', {})
        if relative in ('api', 'worker/scheduler'):
            worker['EnableCatalogMonitoring'] = True
        if relative.startswith('worker/'):
            expected_role = 'scheduler' if relative.endswith('scheduler') else 'collection'
            if worker.get('Role') != expected_role:
                raise RuntimeError('Unexpected worker role: ' + relative)
            research = worker.setdefault('ResearchSchedule', {})
            for family in ('Recommendations', 'Developer'):
                research.setdefault(family, {})['Enabled'] = True
        if config != json.loads(original):
            content = (json.dumps(config, indent=2) + '\n').encode('utf-8')
            changes.append((path, relative.replace('/', '-') + '.json', original, content, path.stat()))

    if not changes:
        print('Requested configuration is already enabled.')
        return None
    backup = backup_root / dt.datetime.now(dt.timezone.utc).strftime('%Y%m%d-%H%M%S-%f')
    backup.mkdir(parents=True, mode=0o700)
    # Root-only directory protects the original connection strings in these copies.
    for path, name, original, content, metadata in changes:
        shutil.copy2(path, backup / name)
    replaced = []
    try:
        for path, name, original, content, metadata in changes:
            replace_private(path, content, metadata)
            replaced.append((path, original, metadata))
    except Exception:
        for path, original, metadata in reversed(replaced):
            replace_private(path, original, metadata)
        raise
    print('Enabled Candidate Monitoring, Recommendations and Developer configuration.')
    print('Genre Discovery remains included in the enabled Charts Discovery schedule.')
    print('Private backups: ' + str(backup))
    return backup


if __name__ == '__main__':
    if not hasattr(os, 'geteuid') or os.geteuid() != 0:
        raise SystemExit('Run this script as root on the existing Ubuntu VPS.')
    os.umask(0o077)
    configure(Path('/etc/roblox-trends'), Path('/root/roblox-trends-discovery-backups'))
    print('Restart the API, collection-roblox and scheduler services; then enable Candidate Monitoring in Scheduler control.')
