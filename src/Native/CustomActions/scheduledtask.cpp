// Scheduled tasks through the Task Scheduler 2.0 COM API.
// Table InstalloScheduledTask: ScheduledTask, Component_, TaskPath (for example \Acme\Updater), Definition (task XML).
// The logon settings come from the <Principal> element of the XML:
//   LogonType ServiceAccount (SYSTEM, LOCAL SERVICE, NETWORK SERVICE), InteractiveToken, S4U and Group are supported;
//   LogonType Password is not (the installer has no password to give).
// Tasks are registered with the security descriptor D:P(A;;FA;;;SY)(A;;FA;;;BA), so only SYSTEM and Administrators can change or delete them.
// Journal: line 1 is the state (added, replaced, removed); for replaced/removed the previous XML is stored in <idx>.xml.
#include "common.h"

#include <taskschd.h>
#include <wrl/client.h>

#include "com.h"

#pragma comment(lib, "taskschd.lib")

namespace installo {
namespace scheduledtask {

namespace {

using Microsoft::WRL::ComPtr;

struct TaskName {
    std::wstring folder;  // "\" or "\Acme"
    std::wstring name;
};

TaskName ParsePath(const std::wstring& path) {
    std::wstring full = path;
    if (full.empty() || full[0] != L'\\') {
        full = L"\\" + full;
    }

    const size_t slash = full.find_last_of(L'\\');
    TaskName result;
    result.folder = slash == 0 ? L"\\" : full.substr(0, slash);
    result.name = full.substr(slash + 1);
    if (result.name.empty()) {
        Fail(L"The scheduled task path '" + path + L"' has no task name.");
    }

    return result;
}

ComPtr<ITaskService> Connect() {
    ComPtr<ITaskService> service;
    HRESULT hr = CoCreateInstance(__uuidof(TaskScheduler), nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&service));
    if (FAILED(hr)) {
        FailHr(L"The Task Scheduler is not available", hr);
    }

    Variant empty1;
    Variant empty2;
    Variant empty3;
    Variant empty4;
    hr = service->Connect(empty1.get(), empty2.get(), empty3.get(), empty4.get());
    if (FAILED(hr)) {
        FailHr(L"Could not connect to the Task Scheduler service", hr);
    }

    return service;
}

// Returns null when the folder does not exist and create is false.
ComPtr<ITaskFolder> OpenFolder(ITaskService* service, const std::wstring& folder, bool create) {
    ComPtr<ITaskFolder> result;
    HRESULT hr = service->GetFolder(Bstr(folder), &result);
    if (SUCCEEDED(hr)) {
        return result;
    }

    if (!create) {
        return nullptr;
    }

    ComPtr<ITaskFolder> root;
    hr = service->GetFolder(Bstr(L"\\"), &root);
    if (FAILED(hr)) {
        FailHr(L"Could not open the root task folder", hr);
    }

    Variant sddl;
    hr = root->CreateFolder(Bstr(folder), sddl.get(), &result);
    if (FAILED(hr)) {
        FailHr(L"Could not create the task folder '" + folder + L"'", hr);
    }

    return result;
}

// Returns the XML of an existing task, or false when there is none.
bool ReadTaskXml(ITaskService* service, const TaskName& task, std::wstring& xml) {
    ComPtr<ITaskFolder> folder = OpenFolder(service, task.folder, false);
    if (folder == nullptr) {
        return false;
    }

    ComPtr<IRegisteredTask> registered;
    if (FAILED(folder->GetTask(Bstr(task.name), &registered)) || registered == nullptr) {
        return false;
    }

    BSTR text = nullptr;
    const HRESULT hr = registered->get_Xml(&text);
    if (FAILED(hr)) {
        FailHr(L"Could not read the existing task '" + task.name + L"'", hr);
    }

    xml = TakeBstr(text);
    return true;
}

void RegisterFromXml(ITaskService* service, const TaskName& task, const std::wstring& xml) {
    ComPtr<ITaskDefinition> definition;
    HRESULT hr = service->NewTask(0, &definition);
    if (FAILED(hr)) {
        FailHr(L"Could not create a task definition", hr);
    }

    hr = definition->put_XmlText(Bstr(xml));
    if (FAILED(hr)) {
        FailHr(L"The task definition XML for '" + task.name + L"' is not valid", hr);
    }

    ComPtr<IPrincipal> principal;
    TASK_LOGON_TYPE logon = TASK_LOGON_NONE;
    std::wstring user;
    if (SUCCEEDED(definition->get_Principal(&principal)) && principal != nullptr) {
        principal->get_LogonType(&logon);
        BSTR id = nullptr;
        if (SUCCEEDED(principal->get_UserId(&id))) {
            user = TakeBstr(id);
        }
    }

    if (logon == TASK_LOGON_PASSWORD) {
        Fail(L"The task '" + task.name + L"' uses LogonType Password, which the installer cannot supply. Use ServiceAccount, S4U or InteractiveToken.");
    }

    // The service accounts are passed by name; the XML may hold their well-known SIDs.
    if (logon == TASK_LOGON_SERVICE_ACCOUNT) {
        if (user == L"S-1-5-18") {
            user = L"SYSTEM";
        } else if (user == L"S-1-5-19") {
            user = L"LOCAL SERVICE";
        } else if (user == L"S-1-5-20") {
            user = L"NETWORK SERVICE";
        }
    }

    Variant userArg;  // empty unless the logon type needs an explicit account
    if (!user.empty() && logon != TASK_LOGON_INTERACTIVE_TOKEN) {
        userArg.SetString(user);
    }

    Variant password;
    Variant sddl;
    sddl.SetString(L"D:P(A;;FA;;;SY)(A;;FA;;;BA)");
    ComPtr<ITaskFolder> folder = OpenFolder(service, task.folder, true);
    ComPtr<IRegisteredTask> registered;
    hr = folder->RegisterTaskDefinition(Bstr(task.name), definition.Get(), TASK_CREATE_OR_UPDATE, userArg.get(), password.get(), logon, sddl.get(), &registered);
    if (FAILED(hr)) {
        FailHr(L"Could not register the scheduled task '" + task.name + L"'", hr);
    }
}

void DeleteTask(ITaskService* service, const TaskName& task) {
    ComPtr<ITaskFolder> folder = OpenFolder(service, task.folder, false);
    if (folder == nullptr) {
        return;
    }

    const HRESULT hr = folder->DeleteTask(Bstr(task.name), 0);
    if (FAILED(hr) && hr != HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND)) {
        FailHr(L"Could not delete the scheduled task '" + task.name + L"'", hr);
    }

    // Remove the (non-root) folder when it is now empty. Best effort.
    if (task.folder != L"\\") {
        ComPtr<IRegisteredTaskCollection> tasks;
        ComPtr<ITaskFolderCollection> subFolders;
        LONG taskCount = 1;
        LONG folderCount = 1;
        if (SUCCEEDED(folder->GetTasks(TASK_ENUM_HIDDEN, &tasks)) && tasks != nullptr) {
            tasks->get_Count(&taskCount);
        }

        if (SUCCEEDED(folder->GetFolders(0, &subFolders)) && subFolders != nullptr) {
            subFolders->get_Count(&folderCount);
        }

        if (taskCount == 0 && folderCount == 0) {
            const TaskName parent = ParsePath(task.folder);
            ComPtr<ITaskFolder> parentFolder = OpenFolder(service, parent.folder, false);
            if (parentFolder != nullptr) {
                parentFolder->DeleteFolder(Bstr(parent.name), 0);
            }
        }
    }
}

void Apply(MSIHANDLE h, const Record& r) {
    ComScope com;
    const TaskName task = ParsePath(r.Require(L"TaskPath"));
    ComPtr<ITaskService> service = Connect();
    const std::wstring state = journal::PathFor(r, L"state");
    const std::wstring backup = journal::PathFor(r, L"xml");
    std::wstring existing;
    const bool exists = ReadTaskXml(service.Get(), task, existing);
    if (r.Get(L"Op") == L"remove") {
        if (exists) {
            journal::Write(backup, ToUtf8(existing));
            journal::Write(state, "removed");
            DeleteTask(service.Get(), task);
            LogInfo(h, L"scheduled task deleted: " + r.Get(L"TaskPath"));
        }

        return;
    }

    const std::wstring xml = r.Require(L"Definition");
    if (exists) {
        journal::Write(backup, ToUtf8(existing));
        journal::Write(state, "replaced");
    } else {
        journal::Write(state, "added");
    }

    RegisterFromXml(service.Get(), task, xml);
    LogInfo(h, L"scheduled task registered: " + r.Get(L"TaskPath"));
}

void Undo(MSIHANDLE h, const Record& r) {
    std::string state;
    if (!journal::Read(journal::PathFor(r, L"state"), state)) {
        return;
    }

    ComScope com;
    const TaskName task = ParsePath(r.Require(L"TaskPath"));
    ComPtr<ITaskService> service = Connect();
    if (state == "added") {
        DeleteTask(service.Get(), task);
        LogInfo(h, L"rollback: scheduled task deleted: " + r.Get(L"TaskPath"));
        return;
    }

    std::string previous;
    if ((state == "replaced" || state == "removed") && journal::Read(journal::PathFor(r, L"xml"), previous)) {
        RegisterFromXml(service.Get(), task, FromUtf8(previous));
        LogInfo(h, L"rollback: scheduled task restored: " + r.Get(L"TaskPath"));
    }
}

}  // namespace

UINT Schedule(MSIHANDLE h) {
    const ScheduleSpec spec{
        L"ScheduledTask", L"InstalloScheduledTask", {L"ScheduledTask", L"Component_", L"TaskPath", L"Definition"},
        L"InstalloScheduledTaskExec", L"InstalloScheduledTaskRollback", false};
    return RunSchedule(h, spec);
}

UINT Execute(MSIHANDLE h) { return RunExecute(h, L"ScheduledTask", Apply); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"ScheduledTask", Undo); }

}  // namespace scheduledtask
}  // namespace installo
