package main

import (
	"errors"
	"path/filepath"
	"reflect"
	"strings"
	"testing"
)

func TestMonitoringEnvironmentDefaultsAndOptOut(t *testing.T) {
	for _, test := range []struct {
		name        string
		environment []string
		budget      string
		catalog     string
	}{
		{"automatic monitoring", nil, "true", "true"},
		{"catalog opt out", []string{"Worker__EnableCatalogMonitoring=false"}, "true", "false"},
		{"all monitoring opt out", []string{"Roblox__SharedBudget__Enabled=false", "Worker__EnableCatalogMonitoring=false"}, "false", "false"},
		{"Windows name casing and last assignment", []string{"Worker__EnableCatalogMonitoring=true", "worker__enablecatalogmonitoring=FALSE"}, "true", "FALSE"},
	} {
		t.Run(test.name, func(t *testing.T) {
			input := append([]string{"Unrelated=value"}, test.environment...)
			original := append([]string{}, input...)
			result, err := monitoringEnvironment(input)
			if err != nil {
				t.Fatal(err)
			}
			for name, want := range map[string]string{
				"Roblox__SharedBudget__Enabled":   test.budget,
				"Worker__EnableCatalogMonitoring": test.catalog,
				"Unrelated":                       "value",
			} {
				assertEnvironmentValue(t, result, name, want)
			}
			if !reflect.DeepEqual(input, original) {
				t.Fatal("preparing child configuration changed the parent environment")
			}
		})
	}
}

func TestMonitoringEnvironmentRejectsUncoordinatedOrInvalidSettings(t *testing.T) {
	for _, environment := range [][]string{
		{"Roblox__SharedBudget__Enabled=false"},
		{"Roblox__SharedBudget__Enabled=false", "Worker__EnableCatalogMonitoring=true"},
		{"Roblox__SharedBudget__Enabled=invalid"},
		{"Worker__EnableCatalogMonitoring="},
	} {
		if _, err := monitoringEnvironment(environment); err == nil {
			t.Fatalf("unsafe or invalid monitoring configuration was accepted: %v", environment)
		}
	}
}

func TestStartServicesWaitsForReadinessAndStartsAllMonitoringRoles(t *testing.T) {
	layout := releaseLayout{api: filepath.Join("release", "api.exe"), worker: filepath.Join("release", "worker.exe")}
	environment, err := monitoringEnvironment([]string{"ConnectionStrings__Trends=fixture", "ASPNETCORE_ENVIRONMENT=Development"})
	if err != nil {
		t.Fatal(err)
	}
	var events []string
	ready := false
	spawn := func(label, executable, workingDir string, env []string, args ...string) error {
		events = append(events, label)
		assertEnvironmentValue(t, env, "ConnectionStrings__Trends", "fixture")
		assertEnvironmentValue(t, env, "Roblox__SharedBudget__Enabled", "true")
		assertEnvironmentValue(t, env, "Worker__EnableCatalogMonitoring", "true")
		if workingDir != filepath.Dir(executable) {
			t.Fatalf("%s has an incorrect working directory", label)
		}
		if label == "api" {
			if executable != layout.api || len(args) != 0 || ready {
				t.Fatal("API must start first from its published executable")
			}
			assertEnvironmentValue(t, env, "ASPNETCORE_ENVIRONMENT", "Production")
			assertEnvironmentValue(t, env, "RobloxTrends__LocalDesktop", "true")
		} else {
			if !ready || executable != layout.worker {
				t.Fatalf("%s started before schema readiness or used the wrong executable", label)
			}
			if !reflect.DeepEqual(args, []string{"--Worker:Role", label, "--Worker:SourceId", "roblox"}) {
				t.Fatalf("%s would execute the wrong worker role: %v", label, args)
			}
			assertEnvironmentValue(t, env, "ASPNETCORE_ENVIRONMENT", "Development")
		}
		return nil
	}
	err = startServices(layout, environment, spawn, func() error {
		if !reflect.DeepEqual(events, []string{"api"}) {
			t.Fatal("workers started before the PostgreSQL schema was checked")
		}
		events = append(events, "ready")
		ready = true
		return nil
	})
	if err != nil {
		t.Fatal(err)
	}
	if !reflect.DeepEqual(events, []string{"api", "ready", "collection", "scheduler", "cleanup"}) {
		t.Fatalf("incomplete or duplicated monitoring process set: %v", events)
	}
}

func TestStartServicesStopsOnReadinessOrChildFailure(t *testing.T) {
	for _, failure := range []string{"api", "ready", "collection", "scheduler", "cleanup"} {
		t.Run(failure, func(t *testing.T) {
			expected := errors.New("fixture startup failure")
			var events []string
			record := func(event string) error {
				events = append(events, event)
				if event == failure {
					return expected
				}
				return nil
			}
			err := startServices(releaseLayout{}, nil,
				func(label, _, _ string, _ []string, _ ...string) error { return record(label) },
				func() error { return record("ready") })
			if !errors.Is(err, expected) {
				t.Fatalf("startup failure was hidden: %v", err)
			}
			if events[len(events)-1] != failure {
				t.Fatalf("another child started after %s failed: %v", failure, events)
			}
		})
	}
}

func assertEnvironmentValue(t *testing.T, environment []string, name, want string) {
	t.Helper()
	count := 0
	for _, entry := range environment {
		key, value, found := strings.Cut(entry, "=")
		if found && strings.EqualFold(key, name) {
			count++
			if value != want {
				t.Fatalf("%s: got %q, want %q", name, value, want)
			}
		}
	}
	if count != 1 {
		t.Fatalf("%s must have exactly one value, found %d", name, count)
	}
}
