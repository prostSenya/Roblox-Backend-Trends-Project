//go:build !windows

package main

// This file lets pure validation helpers run in CI on non-Windows hosts.
// The actual binary distributed to users is built for Windows and uses a Job Object.
type processGroup interface {
	Add(pid int) error
	Close()
}
type noOpGroup struct{}

func newProcessGroup() (processGroup, error) { return noOpGroup{}, nil }
func (noOpGroup) Add(pid int) error          { return nil }
func (noOpGroup) Close()                     {}
