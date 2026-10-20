package main

import (
	"fmt"
	"path/filepath"
	"strings"
)

// These defaults belong to the packaged local application, not to backend hosts.
func monitoringEnvironment(environment []string) ([]string, error) {
	result := append([]string{}, environment...)
	values := make(map[string]bool)
	for _, name := range []string{"Roblox__SharedBudget__Enabled", "Worker__EnableCatalogMonitoring"} {
		value, present := environmentValue(result, name)
		if !present {
			value = "true"
		}
		switch {
		case strings.EqualFold(strings.TrimSpace(value), "true"):
			values[name] = true
		case strings.EqualFold(strings.TrimSpace(value), "false"):
			values[name] = false
		default:
			return nil, fmt.Errorf("%s must be true or false", name)
		}
		result = setEnvironment(result, name, value)
	}
	if values["Worker__EnableCatalogMonitoring"] && !values["Roblox__SharedBudget__Enabled"] {
		return nil, fmt.Errorf("catalog monitoring requires Roblox__SharedBudget__Enabled=true; to disable both, also set Worker__EnableCatalogMonitoring=false")
	}
	return result, nil
}

func environmentValue(environment []string, name string) (string, bool) {
	// Windows environment names are case-insensitive; the last value wins.
	for i := len(environment) - 1; i >= 0; i-- {
		key, value, found := strings.Cut(environment[i], "=")
		if found && strings.EqualFold(key, name) {
			return value, true
		}
	}
	return "", false
}

func setEnvironment(environment []string, name, value string) []string {
	result := make([]string, 0, len(environment)+1)
	for _, entry := range environment {
		key, _, found := strings.Cut(entry, "=")
		if !found || !strings.EqualFold(key, name) {
			result = append(result, entry)
		}
	}
	return append(result, name+"="+value)
}

func startServices(layout releaseLayout, environment []string,
	spawn func(string, string, string, []string, ...string) error, waitReady func() error) error {
	apiEnv := setEnvironment(environment, "ASPNETCORE_ENVIRONMENT", "Production")
	apiEnv = setEnvironment(apiEnv, "RobloxTrends__LocalDesktop", "true")
	if err := spawn("api", layout.api, filepath.Dir(layout.api), apiEnv); err != nil {
		return err
	}
	// API readiness checks PostgreSQL and migrations before any worker can enqueue
	// or execute jobs, or delete expired rows.
	if err := waitReady(); err != nil {
		return err
	}
	for _, role := range []string{"collection", "scheduler", "cleanup"} {
		if err := spawn(role, layout.worker, filepath.Dir(layout.worker), environment,
			"--Worker:Role", role, "--Worker:SourceId", "roblox"); err != nil {
			return err
		}
	}
	return nil
}
