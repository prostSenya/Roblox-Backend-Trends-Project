package main

import (
	"fmt"
	"syscall"
	"unsafe"
)

type processGroup interface {
	Add(pid int) error
	Close()
}

type windowsJob struct{ handle uintptr }

type basicLimitInfo struct {
	PerProcessUserTimeLimit int64
	PerJobUserTimeLimit     int64
	LimitFlags              uint32
	MinimumWorkingSetSize   uintptr
	MaximumWorkingSetSize   uintptr
	ActiveProcessLimit      uint32
	Affinity                uintptr
	PriorityClass           uint32
	SchedulingClass         uint32
}

type ioCounters struct {
	ReadOperationCount  uint64
	WriteOperationCount uint64
	OtherOperationCount uint64
	ReadTransferCount   uint64
	WriteTransferCount  uint64
	OtherTransferCount  uint64
}

type extendedLimitInfo struct {
	BasicLimitInformation basicLimitInfo
	IoInfo                ioCounters
	ProcessMemoryLimit    uintptr
	JobMemoryLimit        uintptr
	PeakProcessMemoryUsed uintptr
	PeakJobMemoryUsed     uintptr
}

var (
	kernel32          = syscall.NewLazyDLL("kernel32.dll")
	createJob         = kernel32.NewProc("CreateJobObjectW")
	setJobInformation = kernel32.NewProc("SetInformationJobObject")
	assignJob         = kernel32.NewProc("AssignProcessToJobObject")
	openProcess       = kernel32.NewProc("OpenProcess")
	closeHandle       = kernel32.NewProc("CloseHandle")
)

func newProcessGroup() (processGroup, error) {
	handle, _, callErr := createJob.Call(0, 0)
	if handle == 0 {
		return nil, fmt.Errorf("CreateJobObjectW: %w", callErr)
	}
	info := extendedLimitInfo{}
	info.BasicLimitInformation.LimitFlags = 0x2000 // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
	result, _, callErr := setJobInformation.Call(handle, 9, uintptr(unsafe.Pointer(&info)), unsafe.Sizeof(info))
	if result == 0 {
		closeHandle.Call(handle)
		return nil, fmt.Errorf("SetInformationJobObject: %w", callErr)
	}
	return &windowsJob{handle: handle}, nil
}

func (j *windowsJob) Add(pid int) error {
	const PROCESS_SET_QUOTA = 0x0100
	const PROCESS_TERMINATE = 0x0001
	process, _, callErr := openProcess.Call(PROCESS_SET_QUOTA|PROCESS_TERMINATE, 0, uintptr(pid))
	if process == 0 {
		return fmt.Errorf("OpenProcess: %w", callErr)
	}
	defer closeHandle.Call(process)
	result, _, callErr := assignJob.Call(j.handle, process)
	if result == 0 {
		return fmt.Errorf("AssignProcessToJobObject: %w", callErr)
	}
	return nil
}

func (j *windowsJob) Close() {
	if j.handle != 0 {
		closeHandle.Call(j.handle)
		j.handle = 0
	}
}
