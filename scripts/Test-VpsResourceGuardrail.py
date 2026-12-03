#!/usr/bin/env python3
"""Offline tests for the live 2-vCPU resource guardrail. No host service is changed."""

import importlib.util
import json
import os
from pathlib import Path
import tempfile
import types
import unittest
from unittest import mock


SOURCE = Path(__file__).with_name('Apply-VpsResourceGuardrail.py')
spec = importlib.util.spec_from_file_location('resource_guardrail', SOURCE)
guardrail = importlib.util.module_from_spec(spec)
spec.loader.exec_module(guardrail)


class ResourcePolicyContractTests(unittest.TestCase):
    def test_deployment_policy_stays_below_half_of_two_cpu_host(self):
        repository = Path(__file__).resolve().parents[1]
        slice_text = (repository / 'deploy/linux-x64/roblox-trends.slice').read_text()
        api = (repository / 'deploy/linux-x64/roblox-trends-api.service').read_text()
        worker = (repository / 'deploy/linux-x64/roblox-trends-worker@.service').read_text()
        installer = (repository / 'deploy/linux-x64/configure.py').read_text()
        self.assertEqual(1, slice_text.count('CPUQuota=60%'))
        self.assertIn('CPUAccounting=true', slice_text)
        self.assertIn('Slice=roblox-trends.slice', api)
        self.assertIn('Slice=roblox-trends.slice', worker)
        self.assertIn("'--cpus', '0.20'", installer)
        self.assertLess(0.60 + 0.20, guardrail.EXPECTED_CPU_COUNT * 0.50)


class LiveUpdaterTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix='resource-guardrail-')
        self.root = Path(self.temporary.name)
        self.install_state = self.root / 'installation.json'
        self.guardrail_state = self.root / 'guardrail.json'
        self.installation = 'a' * 32
        self.install_state.write_text(json.dumps({'format': 1, 'installation': self.installation}))
        os.chmod(self.install_state, 0o600)
        self.managed = {
            self.root / 'roblox-trends.slice': guardrail.SLICE_CONTENT,
            self.root / 'api.conf': guardrail.DROP_IN_CONTENT,
            self.root / 'worker.conf': guardrail.DROP_IN_CONTENT,
        }
        self.patches = [
            mock.patch.object(guardrail, 'INSTALL_STATE', self.install_state),
            mock.patch.object(guardrail, 'GUARDRAIL_STATE', self.guardrail_state),
            mock.patch.object(guardrail, 'MANAGED_FILES', self.managed),
        ]
        for patch in self.patches:
            patch.start()

    def tearDown(self):
        for patch in reversed(self.patches):
            patch.stop()
        self.temporary.cleanup()

    @staticmethod
    def active():
        return ['roblox-trends-api.service', 'roblox-trends-worker@analysis.service']

    def test_apply_sets_both_limits_and_records_recoverable_state(self):
        container = {'HostConfig': {'NanoCpus': 0}}
        commands = []

        def command(arguments):
            commands.append([str(value) for value in arguments])
            return ''

        with (
            mock.patch.object(guardrail, 'installation_state', return_value={'format': 1, 'installation': self.installation}),
            mock.patch.object(guardrail, 'validate_environment', return_value=container),
            mock.patch.object(guardrail, 'active_services', side_effect=self.active),
            mock.patch.object(guardrail, 'install_files'),
            mock.patch.object(guardrail, 'restart_services') as restart,
            mock.patch.object(guardrail, 'verify'),
            mock.patch.object(guardrail, 'run', side_effect=command),
        ):
            guardrail.apply()
        self.assertIn(['docker', 'update', '--cpus', '0.20', guardrail.CONTAINER], commands)
        restart.assert_called_once_with(['roblox-trends-api.service', 'roblox-trends-worker@analysis.service'])
        state = json.loads(self.guardrail_state.read_text())
        self.assertEqual('applied', state['status'])
        self.assertEqual(0, state['originalNanoCpus'])

    def test_active_inventory_includes_optional_worker_instances(self):
        output = """roblox-trends-worker@collection-youtube.service loaded active running fixture
roblox-trends-worker@export.service loaded active running fixture
"""
        with (
            mock.patch.object(guardrail, 'service_is_active', return_value=True),
            mock.patch.object(guardrail, 'run', return_value=output),
        ):
            self.assertEqual([
                'roblox-trends-api.service',
                'roblox-trends-worker@collection-youtube.service',
                'roblox-trends-worker@export.service',
            ], guardrail.active_services())

    def test_resume_merges_a_new_active_worker_before_restart_and_verify(self):
        self.guardrail_state.write_text('{}')
        snapshot = {
            'format': 1,
            'installation': self.installation,
            'status': 'applying',
            'originalNanoCpus': 0,
            'activeServices': ['roblox-trends-api.service'],
            'preexistingFiles': {str(path): False for path in self.managed},
        }
        current = ['roblox-trends-api.service', 'roblox-trends-worker@export.service']
        container = {'HostConfig': {'NanoCpus': 0}}
        with (
            mock.patch.object(guardrail, 'installation_state', return_value={'format': 1, 'installation': self.installation}),
            mock.patch.object(guardrail, 'validate_environment', return_value=container),
            mock.patch.object(guardrail, 'read_secure_json', return_value=snapshot),
            mock.patch.object(guardrail, 'active_services', return_value=current),
            mock.patch.object(guardrail, 'install_files'),
            mock.patch.object(guardrail, 'restart_services') as restart,
            mock.patch.object(guardrail, 'verify') as verify,
            mock.patch.object(guardrail, 'run', return_value=''),
        ):
            guardrail.apply()
        restart.assert_called_once_with(current)
        verify.assert_called_once_with({'format': 1, 'installation': self.installation}, current)
        self.assertEqual('applied', json.loads(self.guardrail_state.read_text())['status'])

    def test_failure_rolls_back_database_limit_and_service_placement(self):
        container = {'HostConfig': {'NanoCpus': 350_000_000}}
        commands = []

        def command(arguments):
            commands.append([str(value) for value in arguments])
            return ''

        with (
            mock.patch.object(guardrail, 'installation_state', return_value={'format': 1, 'installation': self.installation}),
            mock.patch.object(guardrail, 'validate_environment', return_value=container),
            mock.patch.object(guardrail, 'active_services', side_effect=self.active),
            mock.patch.object(guardrail, 'install_files', side_effect=RuntimeError('fixture failure')),
            mock.patch.object(guardrail, 'restart_services'),
            mock.patch.object(guardrail, 'run', side_effect=command),
        ):
            with self.assertRaisesRegex(RuntimeError, 'rolled back'):
                guardrail.apply()
        self.assertIn(['docker', 'update', '--cpus', '0.35', guardrail.CONTAINER], commands)
        self.assertEqual('rolled_back', json.loads(self.guardrail_state.read_text())['status'])

    def test_foreign_container_failure_happens_before_state_or_files(self):
        with (
            mock.patch.object(guardrail, 'installation_state', return_value={'format': 1, 'installation': self.installation}),
            mock.patch.object(guardrail, 'validate_environment', side_effect=RuntimeError('not owned')),
        ):
            with self.assertRaisesRegex(RuntimeError, 'not owned'):
                guardrail.apply()
        self.assertFalse(self.guardrail_state.exists())
        self.assertFalse(any(path.exists() for path in self.managed))

    def test_wrong_cpu_count_fails_before_docker_inspection(self):
        cgroup = self.root / 'cgroup'
        cgroup.mkdir()
        (cgroup / 'cgroup.controllers').write_text('cpu memory\n')
        state = {'installation': self.installation}
        with (
            mock.patch.object(guardrail, 'CGROUP_ROOT', cgroup),
            mock.patch.object(guardrail.os, 'geteuid', return_value=0, create=True),
            mock.patch.object(guardrail.os, 'sched_getaffinity', return_value={0, 1, 2, 3}, create=True),
            mock.patch.object(guardrail, 'inspect_container', side_effect=AssertionError('Docker must not be inspected')),
        ):
            with self.assertRaisesRegex(RuntimeError, 'exactly 2'):
                guardrail.validate_environment(state)

    def test_verify_rejects_a_worker_that_failed_after_restart(self):
        cgroup = self.root / 'cgroup'
        cpu = cgroup / 'roblox-trends.slice'
        cpu.mkdir(parents=True)
        (cpu / 'cpu.max').write_text('60000 100000\n')
        services = ['roblox-trends-api.service', 'roblox-trends-worker@export.service']

        def command(arguments):
            values = [str(value) for value in arguments]
            if values[1:3] == ['show', 'roblox-trends.slice']:
                return '/roblox-trends.slice'
            if values[1] == 'show':
                return 'roblox-trends.slice'
            return ''

        for path, content in self.managed.items():
            path.write_text(content)
        with (
            mock.patch.object(guardrail, 'CGROUP_ROOT', cgroup),
            mock.patch.object(guardrail, 'validate_environment', return_value={'HostConfig': {'NanoCpus': 200_000_000}}),
            mock.patch.object(guardrail, 'service_is_active', side_effect=lambda name: name != services[1]),
            mock.patch.object(guardrail, 'run', side_effect=command),
        ):
            with self.assertRaisesRegex(RuntimeError, 'did not recover'):
                guardrail.verify({'installation': self.installation}, services)


if __name__ == '__main__':
    unittest.main(verbosity=2)
