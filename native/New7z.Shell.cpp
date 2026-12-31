#define UNICODE
#define _UNICODE
#define NOMINMAX
#include <windows.h>
#include <shobjidl.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <roapi.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Data.Json.h>
#include <string>
#include <string_view>
#include <vector>
#include <atomic>
#include <algorithm>
#include <iterator>
#include <limits>

// {642CF40A-831E-42A9-AC63-F5A0ABDD5C17}
const CLSID CLSID_New7z={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x17}};
const CLSID CLSID_New7zClassic={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x18}};
const CLSID CLSID_New7zClassicOpen={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x19}};
const CLSID CLSID_New7zClassicExtractNamed={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x1a}};
const CLSID CLSID_New7zClassicExtractTo={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x1b}};
const CLSID CLSID_New7zClassicExtractHere={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x1c}};
const CLSID CLSID_New7zClassicTest={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x1d}};
const CLSID CLSID_New7zClassicCreate={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x1e}};
const CLSID CLSID_New7zClassicCreate7z={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x1f}};
const CLSID CLSID_New7zClassicCreateZip={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x20}};
const CLSID CLSID_New7zClassicCreateTar={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x21}};
const CLSID CLSID_New7zClassicHash={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x22}};
const CLSID CLSID_New7zClassicHashCrc32={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x23}};
const CLSID CLSID_New7zClassicHashSha1={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x24}};
const CLSID CLSID_New7zClassicHashSha256={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x25}};
const CLSID CLSID_New7zClassicHashAll={0x642cf40a,0x831e,0x42a9,{0xac,0x63,0xf5,0xa0,0xab,0xdd,0x5c,0x26}};
struct ClassicVerbClass{CLSID id;const wchar_t* action;};
static const ClassicVerbClass ClassicVerbClasses[]={
 {CLSID_New7zClassicOpen,L"open"},{CLSID_New7zClassicExtractNamed,L"extract-named"},{CLSID_New7zClassicExtractTo,L"extract-to"},
 {CLSID_New7zClassicExtractHere,L"extract-here"},{CLSID_New7zClassicTest,L"test"},{CLSID_New7zClassicCreate,L"create"},
 {CLSID_New7zClassicCreate7z,L"create-7z"},{CLSID_New7zClassicCreateZip,L"create-zip"},{CLSID_New7zClassicCreateTar,L"create-tar"},
 {CLSID_New7zClassicHash,L"hash"},{CLSID_New7zClassicHashCrc32,L"hash-crc32"},{CLSID_New7zClassicHashSha1,L"hash-sha1"},
 {CLSID_New7zClassicHashSha256,L"hash-sha256"},{CLSID_New7zClassicHashAll,L"hash-all"}};
static HMODULE moduleHandle;
static std::atomic<long> objects{0},locks{0};
// Keep bit assignments in sync with New7z.Core/ExplorerPreferences.cs.
static DWORD commandBit(const std::wstring& action){
 if(action==L"open")return 1;if(action==L"extract-named")return 2;if(action==L"extract-to")return 4;if(action==L"extract-here")return 8;
 if(action==L"test")return 16;if(action==L"create")return 32;if(action==L"create-7z")return 64;if(action==L"create-zip")return 128;if(action==L"create-tar")return 256;
 if(action==L"hash"||action.rfind(L"hash-",0)==0)return 512;return 0;
}
static DWORD canonicalBit(const std::wstring& action){
 if(action==L"hash")return 4096;if(action==L"hash-crc32")return 512;if(action==L"hash-sha1")return 1024;if(action==L"hash-sha256")return 2048;if(action==L"hash-all")return 8192;
 return commandBit(action);
}
static DWORD registryPreference(const wchar_t* name,DWORD fallback){DWORD value=0,bytes=sizeof(value);return RegGetValueW(HKEY_CURRENT_USER,L"Software\\New7z\\Explorer",name,RRF_RT_REG_DWORD,nullptr,&value,&bytes)==ERROR_SUCCESS?value:fallback;}
static constexpr DWORD kCommandMask=1023;
static constexpr DWORD kDefaultCommands=511;
static std::wstring sharedFolder(){
 PWSTR profile=nullptr;
 if(FAILED(SHGetKnownFolderPath(FOLDERID_Profile,0,nullptr,&profile)))return {};
 std::wstring result(profile);CoTaskMemFree(profile);return result+L"\\.new7z-shared";
}
static bool regularDirectory(const std::wstring& path){
 auto attributes=GetFileAttributesW(path.c_str());
 return attributes!=INVALID_FILE_ATTRIBUTES&&(attributes&FILE_ATTRIBUTE_DIRECTORY)&&!(attributes&FILE_ATTRIBUTE_REPARSE_POINT);
}

struct MenuPreferences{bool enabled;DWORD commands;bool english;};
struct RuntimeApartment{
 HRESULT status=RoInitialize(RO_INIT_SINGLETHREADED);
 RuntimeApartment(){if(status==RPC_E_CHANGED_MODE)status=RoInitialize(RO_INIT_MULTITHREADED);}
 ~RuntimeApartment(){if(SUCCEEDED(status))RoUninitialize();}
};
// 255 was "all commands" before the TAR command existed; expand it once. Hash stays off unless chosen.
static DWORD effectiveCommands(DWORD commands,int version){return (commands==255&&version<2?kDefaultCommands:commands)&kCommandMask;}

static bool readSharedPreferences(MenuPreferences& settings){
 auto folder=sharedFolder();if(folder.empty()||!regularDirectory(folder))return false;
 auto path=folder+L"\\explorer.json";
 auto attributes=GetFileAttributesW(path.c_str());
 if(attributes==INVALID_FILE_ATTRIBUTES||(attributes&(FILE_ATTRIBUTE_DIRECTORY|FILE_ATTRIBUTE_REPARSE_POINT)))return false;
 HANDLE file=CreateFileW(path.c_str(),GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,FILE_FLAG_OPEN_REPARSE_POINT,nullptr);
 if(file==INVALID_HANDLE_VALUE)return false;
 char bytes[4097];DWORD read=0;
 const BOOL ok=ReadFile(file,bytes,sizeof(bytes),&read,nullptr);CloseHandle(file);
 if(!ok||read==0||read==sizeof(bytes))return false;
 std::string_view json(bytes,read);
 if(json.substr(0,3)=="\xEF\xBB\xBF")json.remove_prefix(3);
 RuntimeApartment apartment;
 if(FAILED(apartment.status))return false;
 using namespace winrt::Windows::Data::Json;
 JsonObject data{nullptr};
 if(!JsonObject::TryParse(winrt::to_hstring(json),data))return false;
 const auto integer=[&](const wchar_t* key){
   const auto number=data.GetNamedNumber(key);
   if(!(number>=std::numeric_limits<int>::min()&&number<=std::numeric_limits<int>::max()))throw winrt::hresult_invalid_argument();
   auto value=static_cast<int>(number);
   if(value!=number)throw winrt::hresult_invalid_argument();
   return value;
 };
 const auto enabled=integer(L"MenuEnabled"),close=integer(L"AutoCloseOnSuccess");
 if((enabled!=0&&enabled!=1)||(close!=0&&close!=1))return false;
 auto language=data.GetNamedValue(L"Language",nullptr);
 if(language&&language.ValueType()!=JsonValueType::Null){
   const auto name=language.GetString();
   if(name!=L"en"&&name!=L"zh")return false;
   settings.english=name==L"en";
 }
 settings.enabled=enabled!=0;
 settings.commands=effectiveCommands(static_cast<DWORD>(integer(L"Commands")),integer(L"CommandsVersion"));
 return true;
}

static MenuPreferences menuPreferences(){
 const bool systemEnglish=PRIMARYLANGID(GetUserDefaultUILanguage())!=LANG_CHINESE;
 MenuPreferences shared{true,kDefaultCommands,systemEnglish};
 try{if(readSharedPreferences(shared))return shared;}catch(...){}
 wchar_t language[8]{};DWORD bytes=sizeof(language);
 const bool english=RegGetValueW(HKEY_CURRENT_USER,L"Software\\New7z\\Explorer",L"Language",RRF_RT_REG_SZ,nullptr,language,&bytes)==ERROR_SUCCESS?_wcsicmp(language,L"en")==0:systemEnglish;
 return {registryPreference(L"MenuEnabled",1)!=0,
   effectiveCommands(registryPreference(L"Commands",kDefaultCommands),static_cast<int>(registryPreference(L"CommandsVersion",0))),english};
}
static std::wstring appPath(){wchar_t path[32768];GetModuleFileNameW(moduleHandle,path,32768);PathRemoveFileSpecW(path);return std::wstring(path)+L"\\New7z.App.exe";}
static std::vector<std::wstring> getPaths(IShellItemArray* items){std::vector<std::wstring> paths;if(!items)return paths;DWORD count=0;items->GetCount(&count);if(count>10000)return paths;for(DWORD i=0;i<count;i++){IShellItem* item=nullptr;PWSTR path=nullptr;if(SUCCEEDED(items->GetItemAt(i,&item))){if(SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH,&path))){paths.emplace_back(path);CoTaskMemFree(path);}item->Release();}}return paths;}
static bool archive(const std::wstring& path){
 // Keep in sync with ArchiveFormats.FileExtensions, package associations and installer registration.
 static constexpr std::wstring_view extensions[]={L".7z",L".001",L".002",L".lzma",L".lzma86",L".xz",L".txz",L".zip",L".wim",L".apfs",L".ar",L".arj",L".cab",L".chm",L".cpio",L".cramfs",L".dmg",L".ext",L".fat",L".gpt",L".hfs",L".ihex",L".iso",L".lzh",L".lha",L".mbr",L".msi",L".nsis",L".ntfs",L".qcow2",L".rar",L".rpm",L".squashfs",L".udf",L".uefi",L".vdi",L".vhd",L".vhdx",L".vmdk",L".xar",L".z",L".gz",L".tgz",L".bz2",L".tbz",L".tbz2",L".tar",L".gzip",L".bzip2",L".zst",L".zstd",L".tzst",L".lz4"};
 auto attributes=GetFileAttributesW(path.c_str());if(attributes!=INVALID_FILE_ATTRIBUTES&&(attributes&FILE_ATTRIBUTE_DIRECTORY))return false;
 auto ext=std::wstring(PathFindExtensionW(path.c_str()));std::transform(ext.begin(),ext.end(),ext.begin(),towlower);
 for(auto candidate:extensions)if(ext==candidate)return true;
 if(ext.size()<4||!std::all_of(ext.begin()+1,ext.end(),[](wchar_t c){return c>=L'0'&&c<=L'9';}))return false;
 auto base=path.substr(0,path.size()-ext.size());auto format=std::wstring(PathFindExtensionW(base.c_str()));std::transform(format.begin(),format.end(),format.begin(),towlower);
 for(auto candidate:extensions)if(candidate!=L".001"&&candidate!=L".002"&&format==candidate)return true;return false;
}
static bool allArchives(const std::vector<std::wstring>& paths){return !paths.empty()&&std::all_of(paths.begin(),paths.end(),archive);}
static bool singleFile(const std::vector<std::wstring>& paths){
 if(paths.size()!=1)return false;
 const auto attributes=GetFileAttributesW(paths.front().c_str());
 return attributes!=INVALID_FILE_ATTRIBUTES&&!(attributes&FILE_ATTRIBUTE_DIRECTORY);
}
static DWORD selectionMask(const std::vector<std::wstring>& paths){
 if(paths.empty())return 0;
 DWORD mask=allArchives(paths)?(paths.size()==1?30:22):480;
 if(singleFile(paths))mask|=commandBit(L"open");
 return mask;
}
static std::wstring quoteJson(const std::wstring& s){std::wstring out=L"\"";for(auto c:s){if(c==L'"')out+=L"\\\"";else if(c==L'\\')out+=L"\\\\";else if(c<32){wchar_t b[8];swprintf_s(b,L"\\u%04x",unsigned(c));out+=b;}else out+=c;}return out+L"\"";}
// Windows 11 keeps the task process out of Explorer's job object with the desktop app
// breakaway policy. Older systems may reject that attribute, so launch without it there.
static BOOL createDetached(const std::wstring& executable,std::wstring& command,PROCESS_INFORMATION& process,DWORD& error){
 SIZE_T bytes=0;InitializeProcThreadAttributeList(nullptr,1,0,&bytes);
 auto attributes=static_cast<LPPROC_THREAD_ATTRIBUTE_LIST>(HeapAlloc(GetProcessHeap(),0,bytes));
 bool listReady=attributes&&InitializeProcThreadAttributeList(attributes,1,0,&bytes);
 DWORD policy=PROCESS_CREATION_DESKTOP_APP_BREAKAWAY_ENABLE_PROCESS_TREE;
 bool policyReady=listReady&&UpdateProcThreadAttribute(attributes,0,PROC_THREAD_ATTRIBUTE_DESKTOP_APP_POLICY,&policy,sizeof(policy),nullptr,nullptr);
 STARTUPINFOEXW startup{};startup.StartupInfo.cb=policyReady?sizeof(STARTUPINFOEXW):sizeof(STARTUPINFOW);
 DWORD flags=0;
 if(policyReady){startup.lpAttributeList=attributes;flags=EXTENDED_STARTUPINFO_PRESENT;}
 BOOL created=CreateProcessW(executable.c_str(),command.data(),nullptr,nullptr,FALSE,flags,nullptr,nullptr,&startup.StartupInfo,&process);
 error=created?ERROR_SUCCESS:GetLastError();
 if(listReady)DeleteProcThreadAttributeList(attributes);
 if(attributes)HeapFree(GetProcessHeap(),0,attributes);
 return created;
}
static HRESULT dispatch(const std::wstring& action,const std::vector<std::wstring>& paths){
 if(paths.empty())return E_INVALIDARG;
 const auto root=sharedFolder();if(root.empty())return E_FAIL;
 const auto directory=root+L"\\Requests";
 for(const auto* path:{&root,&directory}){
   const auto status=SHCreateDirectoryExW(nullptr,path->c_str(),nullptr);
   if(status!=ERROR_SUCCESS&&status!=ERROR_ALREADY_EXISTS&&status!=ERROR_FILE_EXISTS)return HRESULT_FROM_WIN32(status);
   if(!regularDirectory(*path))return HRESULT_FROM_WIN32(ERROR_ACCESS_DENIED);
 }
 GUID guid;const auto generated=CoCreateGuid(&guid);if(FAILED(generated))return generated;
 wchar_t id[40];StringFromGUID2(guid,id,40);auto file=directory+L"\\"+id+L".json";
 std::wstring json=L"{\"Action\":"+quoteJson(action)+L",\"Paths\":[";for(size_t i=0;i<paths.size();i++){if(i)json+=L",";json+=quoteJson(paths[i]);}json+=L"]}";
 int length=WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,json.c_str(),int(json.size()),nullptr,0,nullptr,nullptr);if(length<=0||length>1024*1024)return E_INVALIDARG;std::string utf8(length,0);WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,json.c_str(),int(json.size()),utf8.data(),length,nullptr,nullptr);
 HANDLE output=CreateFileW(file.c_str(),GENERIC_WRITE,0,nullptr,CREATE_NEW,FILE_ATTRIBUTE_NORMAL,nullptr);if(output==INVALID_HANDLE_VALUE)return HRESULT_FROM_WIN32(GetLastError());DWORD written=0;BOOL ok=WriteFile(output,utf8.data(),DWORD(utf8.size()),&written,nullptr);CloseHandle(output);if(!ok||written!=utf8.size()){DeleteFileW(file.c_str());return E_FAIL;}
 auto executable=appPath();executable=executable.substr(0,executable.find_last_of(L'\\')+1)+L"New7z.ShellHost.exe";auto command=L"\""+executable+L"\" --shell-request \""+file+L"\"";
 PROCESS_INFORMATION process{};DWORD error=ERROR_SUCCESS;
 BOOL created=createDetached(executable,command,process,error);
 if(!created){DeleteFileW(file.c_str());return HRESULT_FROM_WIN32(error);}CloseHandle(process.hThread);CloseHandle(process.hProcess);return S_OK;
}
class Command;
class Commands final:public IEnumExplorerCommand{
 std::atomic<ULONG> refs{1};std::vector<IExplorerCommand*> values;ULONG position=0;
public:
 explicit Commands(std::vector<IExplorerCommand*> list):values(std::move(list)){++objects;}
 ~Commands(){for(auto p:values)p->Release();--objects;}
 HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** out)override{*out=nullptr;if(id==IID_IUnknown||id==__uuidof(IEnumExplorerCommand))*out=this;else return E_NOINTERFACE;AddRef();return S_OK;}
 ULONG STDMETHODCALLTYPE AddRef()override{return ++refs;}ULONG STDMETHODCALLTYPE Release()override{auto n=--refs;if(!n)delete this;return n;}
 HRESULT STDMETHODCALLTYPE Next(ULONG count,IExplorerCommand** out,ULONG* fetched)override{if(!out||(!fetched&&count!=1))return E_POINTER;ULONG n=0;while(n<count&&position<values.size()){out[n]=values[position++];out[n++]->AddRef();}if(fetched)*fetched=n;return n==count?S_OK:S_FALSE;}
 HRESULT STDMETHODCALLTYPE Skip(ULONG count)override{auto available=values.size()-position;position+=ULONG(std::min<size_t>(available,count));return available>=count?S_OK:S_FALSE;}
 HRESULT STDMETHODCALLTYPE Reset()override{position=0;return S_OK;}
 HRESULT STDMETHODCALLTYPE Clone(IEnumExplorerCommand** out)override{for(auto p:values)p->AddRef();auto clone=new Commands(values);clone->position=position;*out=clone;return S_OK;}
};
class Command final:public IExplorerCommand{
 std::atomic<ULONG> refs{1};std::wstring action;std::vector<std::wstring> cached;CLSID canonicalBase;
public:
 explicit Command(std::wstring verb=L"",std::vector<std::wstring> paths={},CLSID base=CLSID_New7z):action(std::move(verb)),cached(std::move(paths)),canonicalBase(base){++objects;}
 ~Command(){--objects;}
 HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** out)override{*out=nullptr;if(id==IID_IUnknown||id==__uuidof(IExplorerCommand))*out=this;else return E_NOINTERFACE;AddRef();return S_OK;}
 ULONG STDMETHODCALLTYPE AddRef()override{return ++refs;}ULONG STDMETHODCALLTYPE Release()override{auto n=--refs;if(!n)delete this;return n;}
 HRESULT STDMETHODCALLTYPE GetTitle(IShellItemArray* items,PWSTR* title)override{
  if(items)cached=getPaths(items);const bool en=menuPreferences().english;std::wstring text=L"New7z";
  if(action==L"open")text=en?L"Open archive":L"打开压缩包";else if(action==L"extract-named")text=en?L"Smart Extract":L"智能解压";
  else if(action==L"extract-to")text=en?L"Extract to…":L"解压到…";else if(action==L"extract-here")text=en?L"Extract here":L"解压到当前文件夹";else if(action==L"test")text=en?L"Test archive":L"测试完整性";
  else if(action==L"create")text=en?L"New archive…":L"新建压缩包…";else if(action==L"create-7z")text=en?L"Compress to 7Z":L"压缩为 7Z";else if(action==L"create-zip")text=en?L"Compress to ZIP":L"压缩为 ZIP";else if(action==L"create-tar")text=en?L"Compress to TAR":L"压缩为 TAR";
  else if(action==L"hash")text=en?L"CRC SHA":L"哈希值";else if(action==L"hash-crc32")text=L"CRC-32";else if(action==L"hash-sha1")text=L"SHA-1";else if(action==L"hash-sha256")text=L"SHA-256";else if(action==L"hash-all")text=en?L"All":L"全部";
  return SHStrDupW(text.c_str(),title);
 }
 HRESULT STDMETHODCALLTYPE GetIcon(IShellItemArray*,PWSTR* icon)override{wchar_t path[32768];GetModuleFileNameW(moduleHandle,path,32768);return SHStrDupW((std::wstring(path)+L",-101").c_str(),icon);}
 HRESULT STDMETHODCALLTYPE GetToolTip(IShellItemArray*,PWSTR* tooltip)override{
  const bool en=menuPreferences().english;
  if(action==L"extract-named")return SHStrDupW(en?L"Extract a single top-level item here; put multiple items in a named folder":L"单个顶层项目直接解压；多个顶层项目解压到同名文件夹",tooltip);
  if(action==L"hash"||action.rfind(L"hash-",0)==0)return SHStrDupW(en?L"Calculate checksums for the selected files":L"计算所选文件的校验和",tooltip);
  return SHStrDupW(en?L"Compress or extract files with New7z":L"使用 New7z 压缩或解压文件",tooltip);
 }
 HRESULT STDMETHODCALLTYPE GetCanonicalName(GUID* id)override{*id=canonicalBase;id->Data1^=canonicalBit(action);return S_OK;}
 HRESULT STDMETHODCALLTYPE GetState(IShellItemArray* items,BOOL,EXPCMDSTATE* state)override{if(items)cached=getPaths(items);const auto preferences=menuPreferences();auto mask=preferences.commands&selectionMask(cached);*state=preferences.enabled&&(action.empty()?mask!=0:(mask&commandBit(action))!=0)?ECS_ENABLED:ECS_HIDDEN;return S_OK;}
 HRESULT STDMETHODCALLTYPE Invoke(IShellItemArray* items,IBindCtx*)override{
  try{
   const auto preferences=menuPreferences();
   if(!preferences.enabled||!(preferences.commands&commandBit(action)))return E_ACCESSDENIED;
   const auto paths=getPaths(items);
   if(action==L"open"&&!singleFile(paths))return E_INVALIDARG;
   return dispatch(action,paths);
  }catch(...){return E_OUTOFMEMORY;}
 }
 HRESULT STDMETHODCALLTYPE GetFlags(EXPCMDFLAGS* flags)override{*flags=action.empty()||action==L"hash"?ECF_HASSUBCOMMANDS:ECF_DEFAULT;return S_OK;}
 HRESULT STDMETHODCALLTYPE EnumSubCommands(IEnumExplorerCommand** result)override{
  *result=nullptr;
  if(action==L"hash")return E_NOTIMPL;
  if(!action.empty())return E_NOTIMPL;std::vector<IExplorerCommand*> list;
  const auto preferences=menuPreferences();auto mask=preferences.enabled?preferences.commands&selectionMask(cached):0;
  auto add=[&](const wchar_t* verb){if(mask&commandBit(verb))list.push_back(new Command(verb,cached,canonicalBase));};
  for(auto verb:{L"open",L"extract-named",L"extract-to",L"extract-here",L"test",L"create",L"create-7z",L"create-zip",L"create-tar"})add(verb);
  *result=new Commands(std::move(list));return S_OK;
 }
};
class Factory final:public IClassFactory{
 std::atomic<ULONG> refs{1};
 CLSID canonicalBase;
 std::wstring action;
public:
 explicit Factory(CLSID base,std::wstring verb=L""):canonicalBase(base),action(std::move(verb)){++objects;}~Factory(){--objects;}
 HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** out)override{*out=nullptr;if(id==IID_IUnknown||id==IID_IClassFactory)*out=this;else return E_NOINTERFACE;AddRef();return S_OK;}
 ULONG STDMETHODCALLTYPE AddRef()override{return ++refs;}ULONG STDMETHODCALLTYPE Release()override{auto n=--refs;if(!n)delete this;return n;}
 HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer,REFIID id,void** out)override{if(outer)return CLASS_E_NOAGGREGATION;auto command=new Command(action,{},canonicalBase);auto hr=command->QueryInterface(id,out);command->Release();return hr;}
 HRESULT STDMETHODCALLTYPE LockServer(BOOL lock)override{if(lock)++locks;else --locks;return S_OK;}
};
STDAPI DllGetClassObject(REFCLSID cls,REFIID id,void** out){
 *out=nullptr;std::wstring action;
 if(cls!=CLSID_New7z&&cls!=CLSID_New7zClassic){
  auto found=std::find_if(std::begin(ClassicVerbClasses),std::end(ClassicVerbClasses),[&](const auto& value){return IsEqualCLSID(cls,value.id);});
  if(found==std::end(ClassicVerbClasses))return CLASS_E_CLASSNOTAVAILABLE;action=found->action;
 }
 auto factory=new Factory(cls,std::move(action));auto hr=factory->QueryInterface(id,out);factory->Release();return hr;
}
STDAPI DllCanUnloadNow(){return objects==0&&locks==0?S_OK:S_FALSE;}
BOOL WINAPI DllMain(HINSTANCE instance,DWORD reason,LPVOID){if(reason==DLL_PROCESS_ATTACH){moduleHandle=instance;DisableThreadLibraryCalls(instance);}return TRUE;}
