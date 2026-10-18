package main

import (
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
