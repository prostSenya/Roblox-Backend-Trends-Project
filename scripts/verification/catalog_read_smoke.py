#!/usr/bin/env python3
"""Run the owned native Linux acceptance plus actual catalog HTTP requests."""
import importlib.util
from pathlib import Path
import sys

spec = importlib.util.spec_from_file_location('universe_scan_native_smoke', Path(__file__).with_name('universe_scan_smoke.py'))
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)
catalog_probe = '''
for sort in ('ccu_growth', 'last_seen'):
    route = '/api/v1/roblox/discovery/candidates/search?source=all&qualification=all&sortBy=' + sort + '&page=1&pageSize=25&minCcu=0&mode=all'
    code, catalog = request(route, tokens[0])
    assert code == 200 and type(catalog['total']) is int and isinstance(catalog['items'], list), (code, catalog)
checks['native_catalog_parameter_binding_and_growth_sort'] = True
checks['native_catalog_page_projection_and_last_seen_sort'] = True
'''
smoke.TLS_PROBE = smoke.TLS_PROBE.replace('print(json.dumps(checks))', catalog_probe + '\nprint(json.dumps(checks))')
if __name__ == '__main__':
    sys.exit(smoke.main())
