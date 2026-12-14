// IIS application pools, sites, applications and virtual directories through the IIS configuration API
// (Microsoft.ApplicationHost.WritableAdminManager, ahadmin.h): the same API appcmd.exe and Microsoft.Web.Administration use, called in
// process, so no command line is built and nothing a user typed can become part of a command.
// Table InstalloIis: Iis, Component_, Kind (Pool|Site|App|VDir), Name, Path, PhysicalPath, AppPool, Bindings, Runtime, Pipeline, Identity,
// Account, PasswordProperty, StartMode, IdleMinutes, RecycleMinutes, RecycleAt, Existing (Fail|Reuse).
//   Pool:  Name = pool name, the other pool columns apply.
//   Site:  Name = site name, PhysicalPath = folder, AppPool, Bindings = "protocol|ip|port|host|thumbprint|store|sni;...".
//   App:   Name = site name, Path = "/app", PhysicalPath, AppPool.
//   VDir:  Name = site name, Path = "/dir" (below the root application of the site), PhysicalPath.
// Ownership: the registry value HKLM\SOFTWARE\Installo\Products\<ProductCode>\Iis\<kind|name> says "this product created that object". An
// uninstall removes only objects with that value, so something that existed before the install (existing: reuse) is never removed. An
// object that exists without the value makes an install fail unless Existing is Reuse.
// The password of an account identity never appears in the table: the scheduler reads the property named in PasswordProperty and hands it
// to the install action as the "Secret" key (first install only, never saved, never logged, not part of the rollback data).
// Journal: line 1 is the state (added, removed, none).
#include "common.h"

#include "com.h"

#include <ahadmin.h>
#include <sddl.h>
#include <wincrypt.h>
#include <wrl/client.h>

#include <algorithm>
#include <cwctype>

#pragma comment(lib, "crypt32.lib")
#pragma comment(lib, "advapi32.lib")

namespace installo {
namespace iis {

using Microsoft::WRL::ComPtr;

namespace {

constexpr const wchar_t* kApplicationHost = L"MACHINE/WEBROOT/APPHOST";
constexpr const wchar_t* kEnableIisHint =
    L" Turn on the Windows feature Internet Information Services first, for example: "
    L"dism /online /enable-feature /featurename:IIS-WebServerRole /featurename:IIS-WebServer /all";

bool IsDigits(const std::wstring& text, size_t maxLength) {
    return !text.empty() && text.size() <= maxLength && std::all_of(text.begin(), text.end(), [](wchar_t c) { return c >= L'0' && c <= L'9'; });
}

bool IsHex(const std::wstring& text) {
    return !text.empty() && std::all_of(text.begin(), text.end(), [](wchar_t c) { return iswxdigit(c) != 0; });
}

bool IsHostName(const std::wstring& host) {
    if (host.empty() || host.size() > 253) {
        return false;
    }

    return std::all_of(host.begin(), host.end(), [](wchar_t c) {
        return (c >= L'a' && c <= L'z') || (c >= L'A' && c <= L'Z') || (c >= L'0' && c <= L'9') || c == L'.' || c == L'-' || c == L'*';
    });
}

bool IsIpText(const std::wstring& ip) {
    if (ip == L"*") {
        return true;
    }

    return !ip.empty() && ip.size() <= 45 && std::all_of(ip.begin(), ip.end(), [](wchar_t c) { return iswxdigit(c) != 0 || c == L'.' || c == L':'; });
}

std::wstring Lower(std::wstring text) {
    for (wchar_t& c : text) {
        c = static_cast<wchar_t>(towlower(c));
    }

    return text;
}

std::wstring Upper(std::wstring text) {
    for (wchar_t& c : text) {
        c = static_cast<wchar_t>(towupper(c));
    }

    return text;
}

std::wstring TrimTrailingBackslash(std::wstring path) {
    while (path.size() > 3 && (path.back() == L'\\' || path.back() == L'/')) {
        path.pop_back();
    }

    return path;
}

// ---------------------------------------------------------------- ownership markers

constexpr const wchar_t* kKeySddl = L"D:P(A;OICI;KA;;;SY)(A;OICI;KA;;;BA)";

class RegKey {
public:
    RegKey() = default;
    ~RegKey() {
        if (key_ != nullptr) {
            RegCloseKey(key_);
        }
    }

    RegKey(const RegKey&) = delete;
    RegKey& operator=(const RegKey&) = delete;
    HKEY* out() { return &key_; }
    HKEY get() const { return key_; }

private:
    HKEY key_ = nullptr;
};

std::wstring OwnerPath(const std::wstring& productCode) {
    if (!IsProductCode(productCode)) {
        Fail(L"The product code is not valid.");
    }

    return L"SOFTWARE\\Installo\\Products\\" + productCode + L"\\Iis";
}

bool Owned(const std::wstring& productCode, const std::wstring& id) {
    RegKey key;
    const LONG rc = RegOpenKeyExW(HKEY_LOCAL_MACHINE, OwnerPath(productCode).c_str(), 0, KEY_READ | KEY_WOW64_64KEY, key.out());
    if (rc == ERROR_FILE_NOT_FOUND || rc == ERROR_PATH_NOT_FOUND) {
        return false;
    }

    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not read which IIS objects this product created", static_cast<DWORD>(rc));
    }

    return RegQueryValueExW(key.get(), id.c_str(), nullptr, nullptr, nullptr, nullptr) == ERROR_SUCCESS;
}

void MarkOwned(const std::wstring& productCode, const std::wstring& id) {
    PSECURITY_DESCRIPTOR descriptor = nullptr;
    if (ConvertStringSecurityDescriptorToSecurityDescriptorW(kKeySddl, SDDL_REVISION_1, &descriptor, nullptr) == FALSE) {
        FailWin32(L"Could not prepare the permissions of the IIS ownership record", GetLastError());
    }

    SECURITY_ATTRIBUTES attributes{};
    attributes.nLength = sizeof(attributes);
    attributes.lpSecurityDescriptor = descriptor;

    RegKey leaf;
    std::wstring prefix;
    const std::vector<std::wstring> parts = Split(OwnerPath(productCode), L'\\');
    LONG rc = ERROR_SUCCESS;
    for (size_t i = 0; i < parts.size() && rc == ERROR_SUCCESS; ++i) {
        prefix += (prefix.empty() ? L"" : L"\\") + parts[i];
        RegKey level;
        RegKey* target = i + 1 == parts.size() ? &leaf : &level;
        rc = RegCreateKeyExW(HKEY_LOCAL_MACHINE, prefix.c_str(), 0, nullptr, 0, KEY_READ | KEY_WRITE | WRITE_DAC | KEY_WOW64_64KEY, &attributes,
                             target->out(), nullptr);
    }

    if (rc == ERROR_SUCCESS) {
        rc = RegSetKeySecurity(leaf.get(), DACL_SECURITY_INFORMATION | PROTECTED_DACL_SECURITY_INFORMATION, descriptor);
    }

    LocalFree(descriptor);
    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not record which IIS objects this product created", static_cast<DWORD>(rc));
    }

    const DWORD one = 1;
    rc = RegSetValueExW(leaf.get(), id.c_str(), 0, REG_DWORD, reinterpret_cast<const BYTE*>(&one), sizeof(one));
    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not record which IIS objects this product created", static_cast<DWORD>(rc));
    }
}

void Unmark(const std::wstring& productCode, const std::wstring& id) {
    RegKey key;
    const LONG rc = RegOpenKeyExW(HKEY_LOCAL_MACHINE, OwnerPath(productCode).c_str(), 0, KEY_SET_VALUE | KEY_WOW64_64KEY, key.out());
    if (rc == ERROR_SUCCESS) {
        RegDeleteValueW(key.get(), id.c_str());
    }
}

// ---------------------------------------------------------------- IIS configuration API

void Check(HRESULT hr, const std::wstring& what) {
    if (FAILED(hr)) {
        FailHr(what, hr);
    }
}

// True when the IIS configuration API can be created (IIS is installed). Used by removals, which must not fail when IIS is gone.
bool IisPresent() {
    ComPtr<IAppHostWritableAdminManager> manager;
    return SUCCEEDED(CoCreateInstance(__uuidof(AppHostWritableAdminManager), nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(manager.GetAddressOf())));
}

class Config {
public:
    Config() {
        const HRESULT hr = CoCreateInstance(__uuidof(AppHostWritableAdminManager), nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(manager_.GetAddressOf()));
        if (FAILED(hr)) {
            Fail(L"IIS is not installed or not enabled on this computer: the IIS configuration API could not be created (" + HexCode(static_cast<unsigned long>(hr)) +
                 L")." + kEnableIisHint);
        }

        Check(manager_->put_CommitPath(Bstr(kApplicationHost)), L"Could not open the IIS configuration");
    }

    ComPtr<IAppHostElement> Section(const wchar_t* name) {
        ComPtr<IAppHostElement> section;
        Check(manager_->GetAdminSection(Bstr(name), Bstr(kApplicationHost), &section), std::wstring(L"Could not read the IIS section ") + name);
        return section;
    }

    void Commit() { Check(manager_->CommitChanges(), L"Could not save the IIS configuration"); }

private:
    ComPtr<IAppHostWritableAdminManager> manager_;
};

ComPtr<IAppHostElement> Child(IAppHostElement* parent, const wchar_t* name) {
    ComPtr<IAppHostElement> child;
    Check(parent->GetElementByName(Bstr(name), &child), std::wstring(L"Could not read the IIS setting group ") + name);
    return child;
}

ComPtr<IAppHostElementCollection> CollectionOf(IAppHostElement* element) {
    ComPtr<IAppHostElementCollection> collection;
    Check(element->get_Collection(&collection), L"Could not read an IIS collection");
    return collection;
}

void Set(IAppHostElement* element, const wchar_t* name, const std::wstring& value) {
    ComPtr<IAppHostProperty> property;
    Check(element->GetPropertyByName(Bstr(name), &property), std::wstring(L"Could not find the IIS setting ") + name);
    Variant variant;
    variant.SetString(value);
    Check(property->put_Value(variant.get()), std::wstring(L"Could not set the IIS setting ") + name);
}

std::wstring Get(IAppHostElement* element, const wchar_t* name) {
    ComPtr<IAppHostProperty> property;
    if (FAILED(element->GetPropertyByName(Bstr(name), &property))) {
        return L"";
    }

    BSTR text = nullptr;
    if (FAILED(property->get_StringValue(&text))) {
        return L"";
    }

    return TakeBstr(text);
}

VARIANT IndexVariant(DWORD index) {
    VARIANT v;
    VariantInit(&v);
    v.vt = VT_I4;
    v.lVal = static_cast<LONG>(index);
    return v;
}

DWORD CountOf(IAppHostElementCollection* collection) {
    DWORD count = 0;
    Check(collection->get_Count(&count), L"Could not read an IIS collection");
    return count;
}

ComPtr<IAppHostElement> ItemOf(IAppHostElementCollection* collection, DWORD index) {
    ComPtr<IAppHostElement> item;
    Check(collection->get_Item(IndexVariant(index), &item), L"Could not read an IIS collection item");
    return item;
}

// Index of the item whose attribute equals value (ignoring case), or -1.
int FindIndex(IAppHostElementCollection* collection, const wchar_t* attribute, const std::wstring& value) {
    const DWORD count = CountOf(collection);
    for (DWORD i = 0; i < count; ++i) {
        const ComPtr<IAppHostElement> item = ItemOf(collection, i);
        if (EqualsIgnoreCase(Get(item.Get(), attribute), value)) {
            return static_cast<int>(i);
        }
    }

    return -1;
}

void DeleteAt(IAppHostElementCollection* collection, int index) {
    Check(collection->DeleteElement(IndexVariant(static_cast<DWORD>(index))), L"Could not delete an IIS item");
}

// ---------------------------------------------------------------- items

enum class Kind { Pool, Site, App, VDir };

struct Item {
    Kind kind = Kind::Pool;
    std::wstring name;      // pool name or site name
    std::wstring path;      // application or virtual directory path ("/app")
    std::wstring owner;     // key of the ownership record
    bool reuse = false;
};

Kind ParseKind(const std::wstring& text) {
    if (text == L"Pool") {
        return Kind::Pool;
    }

    if (text == L"Site") {
        return Kind::Site;
    }

    if (text == L"App") {
        return Kind::App;
    }

    if (text == L"VDir") {
        return Kind::VDir;
    }

    Fail(L"Unknown IIS item kind '" + text + L"'.");
}

const wchar_t* KindWord(Kind kind) {
    switch (kind) {
        case Kind::Pool:
            return L"application pool";
        case Kind::Site:
            return L"site";
        case Kind::App:
            return L"application";
        default:
            return L"virtual directory";
    }
}

bool IsPathText(const std::wstring& path) {
    if (path.size() < 2 || path[0] != L'/' || path.back() == L'/' || path.size() > 200) {
        return false;
    }

    for (const std::wstring& segment : Split(path.substr(1), L'/')) {
        if (segment.empty() || segment == L"." || segment == L"..") {
            return false;
        }
    }

    return std::all_of(path.begin(), path.end(), [](wchar_t c) {
        return (c >= L'a' && c <= L'z') || (c >= L'A' && c <= L'Z') || (c >= L'0' && c <= L'9') || c == L'/' || c == L'.' || c == L'_' || c == L'-' ||
               c == L'~' || c == L' ';
    });
}

bool IsNameText(const std::wstring& name) {
    if (name.empty() || name.size() > 64) {
        return false;
    }

    return std::all_of(name.begin(), name.end(), [](wchar_t c) {
        return (c >= L'a' && c <= L'z') || (c >= L'A' && c <= L'Z') || (c >= L'0' && c <= L'9') || c == L' ' || c == L'.' || c == L'_' || c == L'-';
    });
}

Item ReadItem(const Record& r) {
    Item item;
    item.kind = ParseKind(r.Require(L"Kind"));
    item.name = r.Require(L"Name");
    if (!IsNameText(item.name)) {
        Fail(L"The IIS name '" + item.name + L"' is not valid (use letters, digits, space, '.', '_' and '-', at most 64 characters).");
    }

    item.reuse = EqualsIgnoreCase(r.Get(L"Existing"), L"Reuse");
    if (item.kind == Kind::App || item.kind == Kind::VDir) {
        item.path = r.Require(L"Path");
        if (!IsPathText(item.path)) {
            Fail(L"The IIS path '" + item.path + L"' is not valid (it starts with '/', for example /acme).");
        }
    }

    item.owner = Lower(std::wstring(item.kind == Kind::Pool ? L"pool" : item.kind == Kind::Site ? L"site" : item.kind == Kind::App ? L"app" : L"vdir") +
                       L"|" + item.name + (item.path.empty() ? L"" : L"|" + item.path));
    return item;
}

std::wstring Describe(const Item& item) {
    return std::wstring(KindWord(item.kind)) + L" '" + item.name + (item.path.empty() ? L"" : item.path) + L"'";
}

std::wstring PhysicalPathOf(const Record& r) {
    const std::wstring path = TrimTrailingBackslash(r.Require(L"PhysicalPath"));
    const bool drive = path.size() >= 3 && iswalpha(path[0]) && path[1] == L':' && path[2] == L'\\';
    const bool unc = path.size() > 2 && path[0] == L'\\' && path[1] == L'\\';
    if (!drive && !unc) {
        Fail(L"The IIS physical path '" + path + L"' is not an absolute path.");
    }

    if (path.find(L"..") != std::wstring::npos) {
        Fail(L"The IIS physical path '" + path + L"' must not contain '..'.");
    }

    return path;
}

ComPtr<IAppHostElementCollection> SitesOf(Config& config, ComPtr<IAppHostElement>& section) {
    section = config.Section(L"system.applicationHost/sites");
    return CollectionOf(section.Get());
}

ComPtr<IAppHostElementCollection> PoolsOf(Config& config, ComPtr<IAppHostElement>& section) {
    section = config.Section(L"system.applicationHost/applicationPools");
    return CollectionOf(section.Get());
}

// Finds the application of a site by path ("/" is the root application). Returns false when the site or the application is missing.
bool FindApplication(Config& config, const std::wstring& siteName, const std::wstring& appPath, ComPtr<IAppHostElement>& siteOut,
                     ComPtr<IAppHostElement>& appOut) {
    ComPtr<IAppHostElement> section;
    const ComPtr<IAppHostElementCollection> sites = SitesOf(config, section);
    const int siteIndex = FindIndex(sites.Get(), L"name", siteName);
    if (siteIndex < 0) {
        return false;
    }

    siteOut = ItemOf(sites.Get(), static_cast<DWORD>(siteIndex));
    const ComPtr<IAppHostElementCollection> apps = CollectionOf(siteOut.Get());
    const int appIndex = FindIndex(apps.Get(), L"path", appPath);
    if (appIndex < 0) {
        return false;
    }

    appOut = ItemOf(apps.Get(), static_cast<DWORD>(appIndex));
    return true;
}

bool Exists(Config& config, const Item& item) {
    switch (item.kind) {
        case Kind::Pool: {
            ComPtr<IAppHostElement> section;
            return FindIndex(PoolsOf(config, section).Get(), L"name", item.name) >= 0;
        }
        case Kind::Site: {
            ComPtr<IAppHostElement> section;
            return FindIndex(SitesOf(config, section).Get(), L"name", item.name) >= 0;
        }
        case Kind::App: {
            ComPtr<IAppHostElement> site;
            ComPtr<IAppHostElement> app;
            return FindApplication(config, item.name, item.path, site, app);
        }
        default: {
            ComPtr<IAppHostElement> site;
            ComPtr<IAppHostElement> root;
            if (!FindApplication(config, item.name, L"/", site, root)) {
                return false;
            }

            return FindIndex(CollectionOf(root.Get()).Get(), L"path", item.path) >= 0;
        }
    }
}

void Delete(Config& config, const Item& item) {
    switch (item.kind) {
        case Kind::Pool: {
            ComPtr<IAppHostElement> section;
            const ComPtr<IAppHostElementCollection> pools = PoolsOf(config, section);
            const int index = FindIndex(pools.Get(), L"name", item.name);
            if (index >= 0) {
                DeleteAt(pools.Get(), index);
            }

            break;
        }
        case Kind::Site: {
            ComPtr<IAppHostElement> section;
            const ComPtr<IAppHostElementCollection> sites = SitesOf(config, section);
            const int index = FindIndex(sites.Get(), L"name", item.name);
            if (index >= 0) {
                DeleteAt(sites.Get(), index);
            }

            break;
        }
        case Kind::App: {
            ComPtr<IAppHostElement> site;
            ComPtr<IAppHostElement> app;
            if (FindApplication(config, item.name, item.path, site, app)) {
                const ComPtr<IAppHostElementCollection> apps = CollectionOf(site.Get());
                DeleteAt(apps.Get(), FindIndex(apps.Get(), L"path", item.path));
            }

            break;
        }
        default: {
            ComPtr<IAppHostElement> site;
            ComPtr<IAppHostElement> root;
            if (FindApplication(config, item.name, L"/", site, root)) {
                const ComPtr<IAppHostElementCollection> dirs = CollectionOf(root.Get());
                const int index = FindIndex(dirs.Get(), L"path", item.path);
                if (index >= 0) {
                    DeleteAt(dirs.Get(), index);
                }
            }

            break;
        }
    }
}

void RequireCertificate(const std::wstring& thumbprint, const std::wstring& store) {
    std::vector<BYTE> hash;
    for (size_t i = 0; i + 1 < thumbprint.size(); i += 2) {
        hash.push_back(static_cast<BYTE>(std::stoi(thumbprint.substr(i, 2), nullptr, 16)));
    }

    HCERTSTORE handle = CertOpenStore(CERT_STORE_PROV_SYSTEM_W, 0, 0, CERT_SYSTEM_STORE_LOCAL_MACHINE | CERT_STORE_OPEN_EXISTING_FLAG | CERT_STORE_READONLY_FLAG,
                                      store.c_str());
    if (handle == nullptr) {
        FailWin32(L"Could not open the computer certificate store '" + store + L"'", GetLastError());
    }

    CRYPT_HASH_BLOB blob{};
    blob.cbData = static_cast<DWORD>(hash.size());
    blob.pbData = hash.data();
    PCCERT_CONTEXT found = CertFindCertificateInStore(handle, X509_ASN_ENCODING | PKCS_7_ASN_ENCODING, 0, CERT_FIND_HASH, &blob, nullptr);
    if (found != nullptr) {
        CertFreeCertificateContext(found);
    }

    CertCloseStore(handle, 0);
    if (found == nullptr) {
        Fail(L"The certificate with thumbprint " + Upper(thumbprint) + L" was not found in the computer certificate store '" + store +
             L"'. Install the certificate first (or pass the right thumbprint) and install again.");
    }
}

void AddBindings(IAppHostElement* site, const std::vector<Binding>& bindings) {
    const ComPtr<IAppHostElement> group = Child(site, L"bindings");
    const ComPtr<IAppHostElementCollection> collection = CollectionOf(group.Get());
    for (const Binding& b : bindings) {
        ComPtr<IAppHostElement> element;
        Check(collection->CreateNewElement(Bstr(L"binding"), &element), L"Could not create an IIS binding");
        Set(element.Get(), L"protocol", b.protocol);
        Set(element.Get(), L"bindingInformation", BindingInformation(b));
        if (b.protocol == L"https") {
            RequireCertificate(b.thumbprint, b.store);
            Set(element.Get(), L"certificateHash", Upper(b.thumbprint));
            Set(element.Get(), L"certificateStoreName", b.store);
            if (b.sni) {
                Set(element.Get(), L"sslFlags", L"Sni");
            }
        }

        Check(collection->AddElement(element.Get(), -1), L"Could not add an IIS binding");
    }
}

void CreatePool(Config& config, const Item& item, const Record& r, const std::wstring& secret) {
    const std::wstring runtime = r.Get(L"Runtime");
    const std::wstring pipeline = r.Get(L"Pipeline");
    const std::wstring identity = r.Get(L"Identity");
    const std::wstring startMode = r.Get(L"StartMode");
    const std::wstring idle = r.Get(L"IdleMinutes");
    const std::wstring recycle = r.Get(L"RecycleMinutes");
    const std::wstring recycleAt = r.Get(L"RecycleAt");

    if (!runtime.empty() && runtime != L"none" && runtime != L"v4.0") {
        Fail(L"The managed runtime '" + runtime + L"' is not supported (use none or v4.0).");
    }

    if (!pipeline.empty() && !EqualsIgnoreCase(pipeline, L"integrated") && !EqualsIgnoreCase(pipeline, L"classic")) {
        Fail(L"The pipeline mode '" + pipeline + L"' is not supported (use integrated or classic).");
    }

    if (!startMode.empty() && !EqualsIgnoreCase(startMode, L"OnDemand") && !EqualsIgnoreCase(startMode, L"AlwaysRunning")) {
        Fail(L"The start mode '" + startMode + L"' is not supported (use OnDemand or AlwaysRunning).");
    }

    for (const std::wstring* minutes : {&idle, &recycle}) {
        if (!minutes->empty() && !IsDigits(*minutes, 6)) {
            Fail(L"The IIS minutes value '" + *minutes + L"' is not a whole number.");
        }
    }

    ComPtr<IAppHostElement> section;
    const ComPtr<IAppHostElementCollection> pools = PoolsOf(config, section);
    ComPtr<IAppHostElement> pool;
    Check(pools->CreateNewElement(Bstr(L"add"), &pool), L"Could not create the application pool");
    Set(pool.Get(), L"name", item.name);
    Set(pool.Get(), L"managedRuntimeVersion", runtime == L"v4.0" ? L"v4.0" : L"");
    Set(pool.Get(), L"managedPipelineMode", EqualsIgnoreCase(pipeline, L"classic") ? L"Classic" : L"Integrated");
    Set(pool.Get(), L"startMode", EqualsIgnoreCase(startMode, L"AlwaysRunning") ? L"AlwaysRunning" : L"OnDemand");

    const ComPtr<IAppHostElement> model = Child(pool.Get(), L"processModel");
    if (identity == L"SpecificUser") {
        const std::wstring account = r.Require(L"Account");
        LookupAccountSid(account);  // fails with a readable message when the account does not exist
        if (secret.empty()) {
            Fail(L"The application pool '" + item.name + L"' runs as '" + account +
                 L"' and needs the password, which is only available at the first install. Uninstall the product and install it again.");
        }

        Set(model.Get(), L"identityType", L"SpecificUser");
        Set(model.Get(), L"userName", account);
        Set(model.Get(), L"password", secret);
    } else if (identity == L"LocalSystem" || identity == L"LocalService" || identity == L"NetworkService" || identity == L"ApplicationPoolIdentity") {
        Set(model.Get(), L"identityType", identity);
    } else if (!identity.empty()) {
        Fail(L"The identity '" + identity + L"' is not supported.");
    }

    if (!idle.empty()) {
        Set(model.Get(), L"idleTimeout", TimeSpanFromMinutes(static_cast<unsigned>(std::stoul(idle))));
    }

    if (!recycle.empty() || !recycleAt.empty()) {
        const ComPtr<IAppHostElement> recycling = Child(pool.Get(), L"recycling");
        const ComPtr<IAppHostElement> periodic = Child(recycling.Get(), L"periodicRestart");
        // Only times given: switch the interval off so that the pool restarts at those times only.
        Set(periodic.Get(), L"time", TimeSpanFromMinutes(recycle.empty() ? 0u : static_cast<unsigned>(std::stoul(recycle))));
        if (!recycleAt.empty()) {
            const ComPtr<IAppHostElement> schedule = Child(periodic.Get(), L"schedule");
            const ComPtr<IAppHostElementCollection> times = CollectionOf(schedule.Get());
            for (const std::wstring& time : Split(recycleAt, L',')) {
                if (time.size() != 5 || time[2] != L':' || !IsDigits(time.substr(0, 2), 2) || !IsDigits(time.substr(3, 2), 2) || std::stoi(time.substr(0, 2)) > 23 ||
                    std::stoi(time.substr(3, 2)) > 59) {
                    Fail(L"The recycle time '" + time + L"' is not HH:mm.");
                }

                ComPtr<IAppHostElement> add;
                Check(times->CreateNewElement(Bstr(L"add"), &add), L"Could not create a recycle time");
                Set(add.Get(), L"value", time + L":00");
                Check(times->AddElement(add.Get(), -1), L"Could not add a recycle time");
            }
        }
    }

    Check(pools->AddElement(pool.Get(), -1), L"Could not add the application pool");
    config.Commit();
}

void AddVirtualDirectory(IAppHostElement* application, const std::wstring& path, const std::wstring& physicalPath) {
    const ComPtr<IAppHostElementCollection> dirs = CollectionOf(application);
    ComPtr<IAppHostElement> dir;
    Check(dirs->CreateNewElement(Bstr(L"virtualDirectory"), &dir), L"Could not create a virtual directory");
    Set(dir.Get(), L"path", path);
    Set(dir.Get(), L"physicalPath", physicalPath);
    Check(dirs->AddElement(dir.Get(), -1), L"Could not add a virtual directory");
}

void CreateSite(Config& config, const Item& item, const Record& r) {
    const std::wstring physical = PhysicalPathOf(r);
    const std::vector<Binding> bindings = ParseBindings(r.Require(L"Bindings"));
    ComPtr<IAppHostElement> section;
    const ComPtr<IAppHostElementCollection> sites = SitesOf(config, section);

    unsigned long maxId = 0;
    const DWORD count = CountOf(sites.Get());
    for (DWORD i = 0; i < count; ++i) {
        const ComPtr<IAppHostElement> existing = ItemOf(sites.Get(), i);
        maxId = (std::max)(maxId, wcstoul(Get(existing.Get(), L"id").c_str(), nullptr, 10));
    }

    ComPtr<IAppHostElement> site;
    Check(sites->CreateNewElement(Bstr(L"site"), &site), L"Could not create the site");
    Set(site.Get(), L"name", item.name);
    Set(site.Get(), L"id", std::to_wstring(maxId + 1));

    const ComPtr<IAppHostElementCollection> apps = CollectionOf(site.Get());
    ComPtr<IAppHostElement> root;
    Check(apps->CreateNewElement(Bstr(L"application"), &root), L"Could not create the root application");
    Set(root.Get(), L"path", L"/");
    if (!r.Get(L"AppPool").empty()) {
        Set(root.Get(), L"applicationPool", r.Get(L"AppPool"));
    }

    AddVirtualDirectory(root.Get(), L"/", physical);
    Check(apps->AddElement(root.Get(), -1), L"Could not add the root application");
    AddBindings(site.Get(), bindings);
    Check(sites->AddElement(site.Get(), -1), L"Could not add the site");
    config.Commit();
}

void CreateApplication(Config& config, const Item& item, const Record& r) {
    const std::wstring physical = PhysicalPathOf(r);
    ComPtr<IAppHostElement> site;
    ComPtr<IAppHostElement> root;
    if (!FindApplication(config, item.name, L"/", site, root)) {
        Fail(L"The IIS site '" + item.name + L"' does not exist, so the application '" + item.path + L"' cannot be added to it.");
    }

    const ComPtr<IAppHostElementCollection> apps = CollectionOf(site.Get());
    ComPtr<IAppHostElement> app;
    Check(apps->CreateNewElement(Bstr(L"application"), &app), L"Could not create the application");
    Set(app.Get(), L"path", item.path);
    if (!r.Get(L"AppPool").empty()) {
        Set(app.Get(), L"applicationPool", r.Get(L"AppPool"));
    }

    AddVirtualDirectory(app.Get(), L"/", physical);
    Check(apps->AddElement(app.Get(), -1), L"Could not add the application");
    config.Commit();
}

void CreateVirtualDirectory(Config& config, const Item& item, const Record& r) {
    const std::wstring physical = PhysicalPathOf(r);
    ComPtr<IAppHostElement> site;
    ComPtr<IAppHostElement> root;
    if (!FindApplication(config, item.name, L"/", site, root)) {
        Fail(L"The IIS site '" + item.name + L"' does not exist, so the virtual directory '" + item.path + L"' cannot be added to it.");
    }

    AddVirtualDirectory(root.Get(), item.path, physical);
    config.Commit();
}

void Create(Config& config, const Item& item, const Record& r, const std::wstring& secret) {
    switch (item.kind) {
        case Kind::Pool:
            CreatePool(config, item, r, secret);
            break;
        case Kind::Site:
            CreateSite(config, item, r);
            break;
        case Kind::App:
            CreateApplication(config, item, r);
            break;
        default:
            CreateVirtualDirectory(config, item, r);
            break;
    }
}

void Apply(MSIHANDLE h, const Record& r) {
    const Item item = ReadItem(r);
    const std::wstring state = journal::PathFor(r, L"state");
    const std::wstring productCode = r.Get(L"ProductCode");
    const bool removing = r.Get(L"Op") == L"remove";
    if (removing && !IisPresent()) {
        journal::Write(state, "none");
        LogInfo(h, L"IIS is not installed, so there is nothing to remove for " + Describe(item) + L".");
        Unmark(productCode, item.owner);
        return;
    }

    Config config;
    const bool exists = Exists(config, item);
    const bool owned = Owned(productCode, item.owner);

    if (removing) {
        if (!owned) {
            journal::Write(state, "none");
            LogInfo(h, L"IIS " + Describe(item) + L" was not created by this product, so it is left in place.");
            return;
        }

        if (exists) {
            journal::Write(state, "removed");
            Delete(config, item);
            config.Commit();
            LogInfo(h, L"IIS " + Describe(item) + L" removed.");
        } else {
            journal::Write(state, "none");
        }

        Unmark(productCode, item.owner);
        return;
    }

    if (exists) {
        if (!owned && !item.reuse) {
            Fail(L"The IIS " + Describe(item) + L" already exists and was not created by this product. Remove it, use another name, or set 'existing: reuse' to use it as it is.");
        }

        journal::Write(state, "none");
        LogInfo(h, L"IIS " + Describe(item) + (owned ? L" is already present." : L" already exists and is reused as it is."));
        return;
    }

    journal::Write(state, "added");
    Create(config, item, r, r.Get(L"Secret"));
    MarkOwned(productCode, item.owner);
    LogInfo(h, L"IIS " + Describe(item) + L" created.");
}

void Undo(MSIHANDLE h, const Record& r) {
    std::string state;
    if (!journal::Read(journal::PathFor(r, L"state"), state)) {
        return;
    }

    const Item item = ReadItem(r);
    const std::wstring productCode = r.Get(L"ProductCode");
    if (state == "added") {
        Config config;
        if (Exists(config, item)) {
            Delete(config, item);
            config.Commit();
        }

        Unmark(productCode, item.owner);
        LogInfo(h, L"rollback: IIS " + Describe(item) + L" removed.");
    } else if (state == "removed") {
        Config config;
        if (!Exists(config, item)) {
            // An account password is not available here; Create fails for such a pool with a clear message that is logged by the driver.
            Create(config, item, r, L"");
        }

        MarkOwned(productCode, item.owner);
        LogInfo(h, L"rollback: IIS " + Describe(item) + L" restored.");
    }
}

// Rank of a record in execution order: pools first, then sites, applications and virtual directories (reversed when removing).
int Rank(const Record& record) {
    const std::wstring kind = record.Get(L"Kind");
    int rank = kind == L"Pool" ? 1 : kind == L"Site" ? 2 : kind == L"App" ? 3 : 4;
    if (record.Get(L"Op") == L"remove") {
        rank = 10 - rank;
    }

    return rank;
}

}  // namespace

std::vector<Binding> ParseBindings(const std::wstring& text) {
    std::vector<Binding> result;
    for (const std::wstring& entry : Split(text, L';')) {
        if (Trim(entry).empty()) {
            continue;
        }

        const std::vector<std::wstring> f = Split(entry, L'|');
        if (f.size() != 7) {
            Fail(L"An IIS binding is malformed (expected protocol|ip|port|host|thumbprint|store|sni).");
        }

        Binding b;
        b.protocol = Lower(f[0]);
        b.ip = f[1];
        b.port = f[2];
        b.host = f[3];
        b.thumbprint = f[4];
        b.store = f[5];
        b.sni = f[6] == L"1";
        if (f[6] != L"0" && f[6] != L"1") {
            Fail(L"An IIS binding has an invalid SNI flag.");
        }

        if (b.protocol != L"http" && b.protocol != L"https") {
            Fail(L"The IIS binding protocol '" + f[0] + L"' is not supported (use http or https).");
        }

        if (!IsIpText(b.ip)) {
            Fail(L"The IIS binding address '" + b.ip + L"' is not valid (use * or an IP address).");
        }

        if (!IsDigits(b.port, 5) || std::stoi(b.port) < 1 || std::stoi(b.port) > 65535) {
            Fail(L"The IIS binding port '" + b.port + L"' is not valid (1 to 65535).");
        }

        if (!b.host.empty() && !IsHostName(b.host)) {
            Fail(L"The IIS binding host name '" + b.host + L"' is not valid.");
        }

        if (b.protocol == L"https") {
            if (b.thumbprint.size() != 40 || !IsHex(b.thumbprint)) {
                Fail(L"The IIS https binding needs a certificate thumbprint of 40 hexadecimal digits (got '" + b.thumbprint + L"').");
            }

            if (b.store.empty()) {
                b.store = L"My";
            }

            if (!EqualsIgnoreCase(b.store, L"My") && !EqualsIgnoreCase(b.store, L"WebHosting")) {
                Fail(L"The certificate store '" + b.store + L"' is not supported (use My or WebHosting).");
            }
        } else if (!b.thumbprint.empty() || b.sni) {
            Fail(L"An IIS http binding cannot have a certificate or SNI.");
        }

        result.push_back(b);
    }

    if (result.empty()) {
        Fail(L"An IIS site needs at least one binding.");
    }

    return result;
}

std::wstring BindingInformation(const Binding& b) {
    const std::wstring ip = b.ip.find(L':') != std::wstring::npos ? L"[" + b.ip + L"]" : b.ip;
    return ip + L":" + b.port + L":" + b.host;
}

std::wstring TimeSpanFromMinutes(unsigned minutes) {
    wchar_t buffer[32];
    const unsigned days = minutes / (24 * 60);
    const unsigned rest = minutes % (24 * 60);
    if (days > 0) {
        swprintf_s(buffer, L"%u.%02u:%02u:00", days, rest / 60, rest % 60);
    } else {
        swprintf_s(buffer, L"%02u:%02u:00", rest / 60, rest % 60);
    }

    return buffer;
}

void OrderRecords(std::vector<Record>& records) {
    // Records without a kind (the "save" record) stay in front. Equal ranks keep their table order.
    std::stable_sort(records.begin(), records.end(), [](const Record& a, const Record& b) {
        const int ra = a.Has(L"Kind") ? Rank(a) : 0;
        const int rb = b.Has(L"Kind") ? Rank(b) : 0;
        return ra < rb;
    });
}

namespace {

constexpr const wchar_t* kExecProperty = L"InstalloIisExec";
constexpr const wchar_t* kRollbackProperty = L"InstalloIisRollback";

// After the generic scheduler: put the records in execution order and add the passwords of account identities. A password is read from the
// property named in the table (never from the table), only at the first install, and only the install action gets it.
void PrepareData(MSIHANDLE h) {
    const std::wstring data = GetProperty(h, kExecProperty);
    if (data.empty()) {
        return;
    }

    std::vector<Record> records = ParseData(data);
    for (Record& record : records) {
        if (record.Get(L"Op") != L"install" || record.Get(L"Mode") != L"install" || record.Get(L"Identity") != L"SpecificUser") {
            continue;
        }

        const std::wstring property = record.Get(L"PasswordProperty");
        if (!IsPropertyName(property)) {
            Fail(L"The application pool '" + record.Get(L"Name") + L"' runs as an account but has no password property.");
        }

        const std::wstring password = GetProperty(h, property.c_str());
        if (password.empty()) {
            Fail(L"The password property " + property + L" of the application pool '" + record.Get(L"Name") +
                 L"' is empty. Pass it on the command line, for example msiexec /i package.msi " + property + L"=<password>.");
        }

        if (!IsSafeText(password) || password.find(kRefOpen) != std::wstring::npos || password.find(kRefClose) != std::wstring::npos) {
            Fail(L"The password property " + property + L" contains a character that cannot be used (a control character or U+E000 or U+E001).");
        }

        record.Set(L"Secret", password);
    }

    OrderRecords(records);
    const std::wstring execData = EncodeData(records);

    // The rollback data never carries a password.
    std::vector<Record> plain;
    for (const Record& record : records) {
        Record copy;
        for (const auto& pair : record.Values()) {
            if (pair.first != L"Secret") {
                copy.Set(pair.first, pair.second);
            }
        }

        plain.push_back(std::move(copy));
    }

    MsiSetPropertyW(h, kExecProperty, execData.c_str());
    MsiSetPropertyW(h, kRollbackProperty, EncodeData(plain).c_str());
}

}  // namespace

UINT Schedule(MSIHANDLE h) {
    const ScheduleSpec spec{
        L"Iis", L"InstalloIis",
        {L"Iis", L"Component_", L"Kind", L"Name", L"Path", L"PhysicalPath", L"AppPool", L"Bindings", L"Runtime", L"Pipeline", L"Identity", L"Account",
         L"PasswordProperty", L"StartMode", L"IdleMinutes", L"RecycleMinutes", L"RecycleAt", L"Existing"},
        L"InstalloIisExec", L"InstalloIisRollback", false};
    const UINT rc = RunSchedule(h, spec);
    if (rc != ERROR_SUCCESS) {
        return rc;
    }

    try {
        PrepareData(h);
        return ERROR_SUCCESS;
    } catch (const Error& e) {
        ReportError(h, L"Iis: " + e.message);
    } catch (...) {
        ReportError(h, L"Iis: unexpected internal error.");
    }

    return ERROR_INSTALL_FAILURE;
}

UINT Execute(MSIHANDLE h) { return RunExecute(h, L"Iis", Apply); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"Iis", Undo); }

}  // namespace iis
}  // namespace installo
