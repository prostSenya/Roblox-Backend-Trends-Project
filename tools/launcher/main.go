// Roblox Trends local developer launcher. Build for Windows with Go 1.23+.
// This tool orchestrates existing services; it does not replace PostgreSQL
// or claim to package the .NET runtime.
package main

import (
	"bufio"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"regexp"
	"strconv"
	"strings"
	"time"
)

const (
	urlBase = "http://127.0.0.1:5167"
	uiURL   = urlBase + "/app/index.html"
)

type localState struct {
	BinaryDirectory  string
	DataDirectory    string
	ConnectionString string
	Port             int
}

type userDatabase struct {
	ConnectionString string
	PsqlPath         string
}

type runningProcess struct {
	label string
	cmd   *exec.Cmd
	log   *os.File
	done  chan error
}

type launcher struct {
	root   string
	logger io.Writer
	logs   string
	job    processGroup
	active []*runningProcess
}

func main() {
	err := start()
	if err != nil {
		fmt.Fprintf(os.Stderr, "\n[ERROR] %v\n", err)
		fmt.Println("\nPress ENTER to close this window.")
		bufio.NewReader(os.Stdin).ReadString('\n')
		os.Exit(1)
	}
}

func start() error {
	exe, err := os.Executable()
	if err != nil {
		return err
	}
	root := filepath.Dir(exe)
	layout, err := resolveLayout(root)
	if err != nil {
		return err
	}
	environment, err := monitoringEnvironment(os.Environ())
	if err != nil {
		return err
	}

	appData := os.Getenv("LOCALAPPDATA")
	if appData == "" {
		return errors.New("LOCALAPPDATA is not configured on this Windows machine")
	}
	logs := filepath.Join(appData, "RobloxTrends", "logs")
	if err = os.MkdirAll(logs, 0700); err != nil {
		return err
	}
	file, err := os.OpenFile(filepath.Join(logs, "launcher.log"), os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0600)
	if err != nil {
		return err
	}
	defer file.Close()
	l := &launcher{root: root, logs: logs, logger: io.MultiWriter(os.Stdout, file)}
	defer l.stopAll()
	l.print("=== Roblox Trends / one-click launch (%s) ===", time.Now().Format(time.RFC3339))

	if err = l.checkPort(); err != nil {
		return err
	}
	l.print("Using published, self-contained Windows binaries (no .NET SDK required).")

	statePath := filepath.Join(appData, "RobloxTrends", "dev-state.json")
	settingsPath := filepath.Join(appData, "RobloxTrends", "connection.json")
	connection := strings.TrimSpace(os.Getenv("ConnectionStrings__Trends"))
	local := false
	var state localState
	if connection == "" {
		state, err = readPortableFallback(statePath, settingsPath)
		if err == nil {
			if err = checkLocalState(state, filepath.Join(appData, "RobloxTrends")); err != nil {
				return err
			}
			connection = state.ConnectionString
			local = true
			l.print("Using portable local PostgreSQL (port %d).", state.Port)
			if err = l.startPostgres(state); err != nil {
				return err
			}
			if err = l.applyMigrations(state.BinaryDirectory+string(os.PathSeparator)+"psql.exe", connection, state.Port); err != nil {
				return err
			}
		} else if !errors.Is(err, os.ErrNotExist) {
			return fmt.Errorf("invalid local PostgreSQL state at %s: %w", statePath, err)
		} else {
			var db userDatabase
			if err = readJSON(settingsPath, &db); err != nil {
				if errors.Is(err, os.ErrNotExist) {
					return fmt.Errorf("database not configured: create %s from connection.example.json (PostgreSQL 17 must be installed once)", settingsPath)
				}
				return fmt.Errorf("invalid %s: %w", settingsPath, err)
			}
			fields := parseConnection(db.ConnectionString)
			port, portErr := strconv.Atoi(fields["port"])
			if portErr != nil || port < 1024 || port > 65535 || !validLocalConnection(fields) {
				return fmt.Errorf("invalid local connection in %s (Host must be 127.0.0.1/localhost, and Port, Database, Username and Password are required)", settingsPath)
			}
			psql, psqlErr := findPsql(db.PsqlPath)
			if psqlErr != nil {
				return psqlErr
			}
			connection = db.ConnectionString
			local = true
			l.print("Using Windows PostgreSQL service (port %d).", port)
			l.print("Checking the PostgreSQL Windows service...")
			if err = l.ensurePostgresService(port); err != nil {
				return err
			}
			if err = l.applyMigrations(psql, connection, port); err != nil {
				return err
			}
		}
	} else {
		l.print("Using PostgreSQL connection from ConnectionStrings__Trends.")
		l.print("Automatic migrations are disabled for environment-configured PostgreSQL. Ensure deploy.sql has been applied.")
	}

	if !local {
		l.print("PostgreSQL process management is disabled in custom-connection mode.")
	}

	l.job, err = newProcessGroup()
	if err != nil {
		return fmt.Errorf("could not set up process cleanup: %w", err)
	}

	env := setEnvironment(environment, "ConnectionStrings__Trends", connection)
	env = setEnvironment(env, "DOTNET_CLI_TELEMETRY_OPTOUT", "1")
	if err = startServices(layout, env, l.spawn, func() error {
		l.print("Waiting for API and PostgreSQL schema readiness before starting workers...")
		return l.waitReady(75 * time.Second)
	}); err != nil {
		return err
	}
	l.print("READY: API, Roblox collection worker, scheduler and retention cleanup are running.")
	catalogMonitoring, _ := environmentValue(env, "Worker__EnableCatalogMonitoring")
	sharedBudget, _ := environmentValue(env, "Roblox__SharedBudget__Enabled")
	l.print("Catalog monitoring: %s; shared Roblox HTTP budget: %s.", catalogMonitoring, sharedBudget)
	l.print("Interface: %s", uiURL)
	if err := exec.Command("rundll32.exe", "url.dll,FileProtocolHandler", uiURL).Start(); err != nil {
		l.print("Could not open the browser automatically: %v", err)
	}
	l.print("Logs: %s (api.log, collection.log, scheduler.log, cleanup.log)", logs)
	l.print("Keep this window open while using the interface. Press ENTER to stop API and all workers.")
	input := make(chan struct{}, 1)
	go func() { bufio.NewReader(os.Stdin).ReadString('\n'); input <- struct{}{} }()
	for {
		select {
		case <-input:
			l.print("Stopping API, collection worker, scheduler and cleanup; PostgreSQL/data are preserved.")
			return nil
		case <-time.After(2 * time.Second):
			for _, child := range l.active {
				select {
				case e := <-child.done:
					return fmt.Errorf("%s exited unexpectedly: %v; see %s", child.label, e, child.log.Name())
				default:
				}
			}
		}
	}
}

func (l *launcher) print(format string, a ...any) {
	fmt.Fprintf(l.logger, format+"\n", a...)
}

func (l *launcher) checkPort() error {
	// Reject any listener, not only an instance of our HTTP API.
	conn, err := net.DialTimeout("tcp", "127.0.0.1:5167", 700*time.Millisecond)
	if err == nil {
		conn.Close()
		return errors.New("port 5167 is already occupied. Close the previous API/launcher instance first")
	}
	return nil
}

// releaseLayout is independent from any source checkout or .NET SDK.
// All paths are resolved relative to the executable, not the process CWD.
type releaseLayout struct {
	api    string
	worker string
	sql    string
}

func resolveLayout(root string) (releaseLayout, error) {
	layout := releaseLayout{
		api:    filepath.Join(root, "app", "api", "RobloxTrendsWebApi.exe"),
		worker: filepath.Join(root, "app", "worker", "Roblox.Trends.Worker.exe"),
		sql:    filepath.Join(root, "db", "deploy.sql"),
	}
	for label, path := range map[string]string{"API": layout.api, "worker": layout.worker, "migrations": layout.sql} {
		info, err := os.Stat(path)
		if err != nil || info.IsDir() {
			return releaseLayout{}, fmt.Errorf("incomplete Windows release: %s not found at %s; build it with Build-Release.cmd from the repository", label, path)
		}
	}
	return layout, nil
}

func readJSON(filename string, target any) error {
	f, err := os.Open(filename)
	if err != nil {
		return err
	}
	defer f.Close()
	return json.NewDecoder(io.LimitReader(f, 1024*64)).Decode(target)
}

func readState(filename string) (localState, error) {
	var state localState
	err := readJSON(filename, &state)
	return state, err
}

// Explicit connection.json settings take precedence even when malformed. Returning
// ErrNotExist selects the existing explicit-settings branch; it must fail on its
// own error rather than silently opening a different portable database.
func readPortableFallback(statePath, settingsPath string) (localState, error) {
	if _, err := os.Stat(settingsPath); err == nil {
		return localState{}, os.ErrNotExist
	} else if !errors.Is(err, os.ErrNotExist) {
		return localState{}, fmt.Errorf("checking explicit PostgreSQL settings at %s: %w", settingsPath, err)
	}
	return readState(statePath)
}

func validLocalConnection(fields map[string]string) bool {
	host := strings.ToLower(fields["host"])
	return (host == "127.0.0.1" || host == "localhost") &&
		regexp.MustCompile(`^[a-zA-Z_][a-zA-Z0-9_]*$`).MatchString(fields["database"]) &&
		fields["password"] != "" && (fields["username"] != "" || fields["user id"] != "")
}

func findPsql(userPath string) (string, error) {
	candidates := []string{userPath}
	for _, key := range []string{"ProgramFiles", "ProgramW6432"} {
		if directory := os.Getenv(key); directory != "" {
			candidates = append(candidates, filepath.Join(directory, "PostgreSQL", "17", "bin", "psql.exe"))
		}
	}
	for _, path := range candidates {
		if path == "" {
			continue
		}
		info, err := os.Stat(path)
		if err == nil && !info.IsDir() {
			return path, nil
		}
	}
	return "", errors.New("psql.exe not found. Install PostgreSQL 17 or specify its absolute path in connection.json (PsqlPath)")
}

func insideDir(parent, child string) bool {
	relative, err := filepath.Rel(parent, child)
	return err == nil && relative != ".." && !filepath.IsAbs(relative) && !strings.HasPrefix(relative, ".."+string(os.PathSeparator))
}

func parseConnection(s string) map[string]string {
	values := make(map[string]string)
	for _, segment := range strings.Split(s, ";") {
		parts := strings.SplitN(segment, "=", 2)
		if len(parts) == 2 {
			values[strings.ToLower(strings.TrimSpace(parts[0]))] = strings.TrimSpace(parts[1])
		}
	}
	return values
}

func checkLocalState(s localState, localRoot string) error {
	if s.Port < 1024 || s.Port > 65535 || s.BinaryDirectory == "" || s.DataDirectory == "" || s.ConnectionString == "" {
		return errors.New("invalid local dev-state.json (PostgreSQL fields are missing or port is invalid)")
	}
	if !insideDir(localRoot, s.BinaryDirectory) || !insideDir(localRoot, s.DataDirectory) {
		return errors.New("local PostgreSQL binary/data directories must be inside %LOCALAPPDATA%/RobloxTrends")
	}
	if _, err := os.Stat(filepath.Join(s.DataDirectory, "PG_VERSION")); err != nil {
		return errors.New("local PostgreSQL is not initialized (PG_VERSION missing)")
	}
	for _, filename := range []string{"pg_ctl.exe", "psql.exe"} {
		if _, err := os.Stat(filepath.Join(s.BinaryDirectory, filename)); err != nil {
			return fmt.Errorf("PostgreSQL binary %s is absent: %w", filename, err)
		}
	}
	fields := parseConnection(s.ConnectionString)
	port, err := strconv.Atoi(fields["port"])
	if err != nil || port != s.Port {
		return errors.New("PostgreSQL connection port is inconsistent with dev-state.json")
	}
	host := strings.ToLower(fields["host"])
	if host != "127.0.0.1" && host != "localhost" {
		return errors.New("dev-state.json must target local PostgreSQL (127.0.0.1 or localhost)")
	}
	if !regexp.MustCompile(`^[a-zA-Z_][a-zA-Z0-9_]*$`).MatchString(fields["database"]) || fields["password"] == "" || fields["username"] == "" && fields["user id"] == "" {
		return errors.New("database/user/password missing or database name is invalid in dev-state.json")
	}
	return nil
}

func (l *launcher) startPostgres(state localState) error {
	pgctl := filepath.Join(state.BinaryDirectory, "pg_ctl.exe")
	status := exec.Command(pgctl, "-D", state.DataDirectory, "status")
	if err := status.Run(); err == nil {
		l.print("PostgreSQL is already running; keeping the existing instance.")
		return nil
	}
	l.print("Starting local PostgreSQL...")
	cmd := exec.Command(pgctl, "-D", state.DataDirectory, "-l", filepath.Join(filepath.Dir(state.DataDirectory), "postgres-launcher.log"), "-w", "-o", "-h 127.0.0.1 -p "+strconv.Itoa(state.Port), "start")
	if out, err := cmd.CombinedOutput(); err != nil {
		return fmt.Errorf("PostgreSQL startup failed: %s: %w", strings.TrimSpace(string(out)), err)
	}
	l.print("PostgreSQL started (port %d).", state.Port)
	return nil
}

func (l *launcher) ensurePostgresService(port int) error {
	address := "127.0.0.1:" + strconv.Itoa(port)
	conn, err := net.DialTimeout("tcp", address, time.Second)
	if err == nil {
		conn.Close()
		l.print("PostgreSQL service is listening on %s.", address)
		return nil
	}
	l.print("PostgreSQL is not listening; trying to start the Windows service...")
	out, runErr := exec.Command("sc.exe", "start", "postgresql-x64-17").CombinedOutput()
	if runErr != nil {
		return fmt.Errorf("cannot start PostgreSQL service (try services.msc → postgresql-x64-17): %w; %s", runErr, strings.TrimSpace(string(out)))
	}
	for i := 0; i < 30; i++ {
		conn, err = net.DialTimeout("tcp", address, 600*time.Millisecond)
		if err == nil {
			conn.Close()
			l.print("PostgreSQL service started.")
			return nil
		}
		time.Sleep(500 * time.Millisecond)
	}
	return fmt.Errorf("PostgreSQL service did not become available on %s; inspect Windows Services and database logs", address)
}

func (l *launcher) applyMigrations(psql string, connection string, port int) error {
	l.print("Applying versioned, idempotent PostgreSQL migrations...")
	fields := parseConnection(connection)
	username := fields["username"]
	if username == "" {
		username = fields["user id"]
	}
	sql := filepath.Join(l.root, "db", "deploy.sql")
	if _, err := os.Stat(sql); err != nil {
		return fmt.Errorf("migration file missing: %w", err)
	}
	cmd := exec.Command(psql, "-h", "127.0.0.1", "-p", strconv.Itoa(port), "-U", username, "-d", fields["database"], "-v", "ON_ERROR_STOP=1", "-f", sql)
	cmd.Env = append(os.Environ(), "PGPASSWORD="+fields["password"], "PGCONNECT_TIMEOUT=8")
	logfile, err := os.OpenFile(filepath.Join(l.logs, "migrations.log"), os.O_CREATE|os.O_TRUNC|os.O_WRONLY, 0600)
	if err != nil {
		return err
	}
	defer logfile.Close()
	cmd.Stdout, cmd.Stderr = logfile, logfile
	if err = cmd.Run(); err != nil {
		return fmt.Errorf("PostgreSQL migrations failed: %w; see %s (check database/service exists and login is valid)", err, logfile.Name())
	}
	l.print("PostgreSQL schema is up to date.")
	return nil
}

func (l *launcher) spawn(label, executable, workingDir string, environment []string, args ...string) error {
	logfile, err := os.OpenFile(filepath.Join(l.logs, label+".log"), os.O_CREATE|os.O_TRUNC|os.O_WRONLY, 0600)
	if err != nil {
		return err
	}
	cmd := exec.Command(executable, args...)
	cmd.Dir, cmd.Env, cmd.Stdout, cmd.Stderr = workingDir, environment, logfile, logfile
	if err := cmd.Start(); err != nil {
		logfile.Close()
		return fmt.Errorf("starting published %s: %w", label, err)
	}
	if err := l.job.Add(cmd.Process.Pid); err != nil {
		cmd.Process.Kill()
		cmd.Wait()
		logfile.Close()
		return fmt.Errorf("registering %s for cleanup: %w", label, err)
	}
	p := &runningProcess{label: label, cmd: cmd, log: logfile, done: make(chan error, 1)}
	l.active = append(l.active, p)
	go func() { p.done <- cmd.Wait() }()
	l.print("Started %s, PID %d.", label, cmd.Process.Pid)
	return nil
}

func (l *launcher) waitReady(timeout time.Duration) error {
	client := &http.Client{Timeout: 2 * time.Second}
	deadline := time.Now().Add(timeout)
	var last string
	for time.Now().Before(deadline) {
		for _, p := range l.active {
			select {
			case err := <-p.done:
				return fmt.Errorf("%s exited before readiness: %v (log: %s)", p.label, err, p.log.Name())
			default:
			}
		}
		resp, err := client.Get(urlBase + "/health/ready")
		if err != nil {
			last = err.Error()
		} else {
			if resp.StatusCode == http.StatusOK {
				resp.Body.Close()
				return nil
			}
			last = fmt.Sprintf("readiness HTTP %d", resp.StatusCode)
			resp.Body.Close()
		}
		time.Sleep(750 * time.Millisecond)
	}
	return fmt.Errorf("API/PostgreSQL not ready after %s (%s). Logs are in %s", timeout, last, l.logs)
}

func (l *launcher) stopAll() {
	if l.job != nil {
		l.job.Close()
	}
	for _, p := range l.active {
		p.log.Close()
	}
}
