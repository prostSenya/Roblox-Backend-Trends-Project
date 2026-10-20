package main

import (
	"encoding/json"
	"errors"
	"os"
	"path/filepath"
	"testing"
)

func TestConnectionParsing(t *testing.T) {
	parsed := parseConnection("Host=127.0.0.1; Port=5437; Database=trends; Username=trends;Password=localonly")
	if parsed["port"] != "5437" || parsed["database"] != "trends" || parsed["username"] != "trends" {
		t.Fatalf("unexpected fields: %v", parsed)
	}
}
func TestRejectsRemoteAndInvalidState(t *testing.T) {
	root := t.TempDir()
	bin := filepath.Join(root, "tools", "bin")
	data := filepath.Join(root, "pgdata")
	if err := os.MkdirAll(bin, 0700); err != nil {
		t.Fatal(err)
	}
	if err := os.MkdirAll(data, 0700); err != nil {
		t.Fatal(err)
	}
	for _, file := range []string{filepath.Join(bin, "psql.exe"), filepath.Join(bin, "pg_ctl.exe"), filepath.Join(data, "PG_VERSION")} {
		if err := os.WriteFile(file, []byte("stub"), 0600); err != nil {
			t.Fatal(err)
		}
	}
	s := localState{Port: 5437, BinaryDirectory: bin, DataDirectory: data, ConnectionString: "Host=127.0.0.1;Port=5437;Database=trends;Username=trends;Password=local"}
	if err := checkLocalState(s, root); err != nil {
		t.Fatal(err)
	}
	s.ConnectionString = "Host=some-db.example.org;Port=5437;Database=trends;Username=trends;Password=local"
	if err := checkLocalState(s, root); err == nil {
		t.Fatal("remote host must be rejected")
	}
	s.ConnectionString = "Host=127.0.0.1;Port=5437;Database=trends;Username=trends;Password=local"
	s.DataDirectory = filepath.Join(root, "..", "somewhere")
	if err := checkLocalState(s, root); err == nil {
		t.Fatal("outside data path must be rejected")
	}
}

func TestResolveReleaseWithoutSourceTree(t *testing.T) {
	root := t.TempDir()
	paths := []string{
		filepath.Join(root, "app", "api", "RobloxTrendsWebApi.exe"),
		filepath.Join(root, "app", "worker", "Roblox.Trends.Worker.exe"),
		filepath.Join(root, "db", "deploy.sql"),
	}
	for _, path := range paths {
		if err := os.MkdirAll(filepath.Dir(path), 0700); err != nil {
			t.Fatal(err)
		}
		if err := os.WriteFile(path, []byte("fixture"), 0600); err != nil {
			t.Fatal(err)
		}
	}
	layout, err := resolveLayout(root)
	if err != nil {
		t.Fatal(err)
	}
	if layout.api != paths[0] || layout.worker != paths[1] || layout.sql != paths[2] {
		t.Fatalf("wrong release layout: %+v", layout)
	}
}

func TestResolveReleaseFailsIfWorkerMissing(t *testing.T) {
	root := t.TempDir()
	if _, err := resolveLayout(root); err == nil {
		t.Fatal("missing release binaries must be rejected before database changes")
	}
}

func TestExplicitDatabaseSettingsTakePrecedenceOverPortableState(t *testing.T) {
	for _, test := range []struct {
		name              string
		settings          string
		state             string
		settingsMalformed bool
	}{
		{"both configured", `{"ConnectionString":"explicit database"}`, `{"ConnectionString":"portable database","Port":55432}`, false},
		{"portable state malformed", `{"ConnectionString":"explicit database"}`, `{broken`, false},
		{"explicit settings malformed", `{broken`, `{"ConnectionString":"portable database","Port":55432}`, true},
	} {
		t.Run(test.name, func(t *testing.T) {
			root := t.TempDir()
			settingsPath := filepath.Join(root, "connection.json")
			statePath := filepath.Join(root, "dev-state.json")
			if err := os.WriteFile(settingsPath, []byte(test.settings), 0600); err != nil {
				t.Fatal(err)
			}
			if err := os.WriteFile(statePath, []byte(test.state), 0600); err != nil {
				t.Fatal(err)
			}
			state, err := readPortableFallback(statePath, settingsPath)
			if !errors.Is(err, os.ErrNotExist) || state != (localState{}) {
				t.Fatalf("explicit settings must select the explicit branch without loading portable state: %v", err)
			}
			var settings userDatabase
			err = readJSON(settingsPath, &settings)
			if test.settingsMalformed {
				if err == nil {
					t.Fatal("malformed explicit settings must fail rather than select the portable database")
				}
			} else if err != nil || settings.ConnectionString != "explicit database" {
				t.Fatalf("the explicit database configuration was not preserved: %v", err)
			}
		})
	}
}

func TestPortableDatabaseStateIsUsedOnlyWhenExplicitSettingsAreMissing(t *testing.T) {
	root := t.TempDir()
	settingsPath := filepath.Join(root, "connection.json")
	statePath := filepath.Join(root, "dev-state.json")
	want := localState{ConnectionString: "portable database", Port: 55432}
	content, err := json.Marshal(want)
	if err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(statePath, content, 0600); err != nil {
		t.Fatal(err)
	}
	state, err := readPortableFallback(statePath, settingsPath)
	if err != nil || state != want {
		t.Fatalf("portable fallback was not selected when explicit settings were absent: %v", err)
	}
	if err := os.WriteFile(statePath, []byte(`{broken`), 0600); err != nil {
		t.Fatal(err)
	}
	if _, err := readPortableFallback(statePath, settingsPath); err == nil {
		t.Fatal("an invalid selected portable state must fail")
	}
}
