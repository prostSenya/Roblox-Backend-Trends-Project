# Roblox Trends API Contracts

This backend-owned package contains the request and response data for the existing REST API: games, classification, collection, analysis, import/export, discovery, growth, monitoring and research.

`Roblox.Trends.Application.Discovery`, `.Growth`, `.Monitoring` and `.Mechanics` namespaces are retained for source and JSON compatibility. Their types in this package are data records. Server policies, calculators, service interfaces and infrastructure remain in the backend assemblies.

Use the exact package version declared by the client and the checked SHA-256 manifest. Publish from the backend with `tools/Publish-Contracts.ps1`; import its binary package into the client local feed with `tools/Sync-BackendContracts.ps1`. Changes to the public wire contract require a new reviewed package version. Null, zero, UTC timestamps, policy versions and evidence strings preserve their server meanings.
