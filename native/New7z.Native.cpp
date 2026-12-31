#define NOMINMAX
#include <windows.h>
#include <propidl.h>
#include <oleauto.h>
#include <shellapi.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <urlmon.h>
#include <string>
#include <vector>
#include <algorithm>
#include <atomic>
#include <climits>
#include <memory>
#include <mutex>
#include <sstream>
#include <unordered_map>
#include "../7zSdk/Source/CPP/Common/MyInitGuid.h"
#include "../7zSdk/Source/C/CpuArch.h"
#include "../7zSdk/Source/CPP/7zip/Archive/IArchive.h"
#include "../7zSdk/Source/CPP/7zip/Archive/Rar/RarHeader.h"
#include "../7zSdk/Source/CPP/7zip/ICoder.h"
#include "../7zSdk/Source/CPP/7zip/IPassword.h"

using Progress = int(__cdecl*)(unsigned long long, unsigned long long, void*);
// prepare (0): S_FALSE skips the item; commit (1): called only after CRC success
// and after closing its output stream. Managed exceptions never cross this ABI.
using ExtractItem = int(__cdecl*)(UInt32, int, void*);
constexpr HRESULT PasswordRequired=HRESULT(0x80040201), SizeLimit=HRESULT(0x80040202), DataInvalid=HRESULT(0x80040203), UpdateUnsupported=HRESULT(0x80040204);
using Creator=HRESULT(WINAPI*)(const GUID*,const GUID*,void**);
using HandlerProp=HRESULT(WINAPI*)(UInt32,PROPID,PROPVARIANT*);
static HMODULE engine=nullptr;
static Creator createObject=nullptr;
static HandlerProp getHandlerProp=nullptr;
static std::mutex initMutex;
thread_local std::wstring errorText;
thread_local std::wstring dragDiagnostics;

static void traceDrag(const wchar_t* event,DWORD value) noexcept{try{if(dragDiagnostics.size()<4096)dragDiagnostics+=std::wstring(event)+L"="+std::to_wstring(value)+L"\n";}catch(...){}}
#define API extern "C" __declspec(dllexport)
#define METHOD(name, args) HRESULT STDMETHODCALLTYPE name args noexcept override
#define REFS \
 std::atomic<ULONG> refs{1}; \
 ULONG STDMETHODCALLTYPE AddRef() noexcept override{return ++refs;} \
 ULONG STDMETHODCALLTYPE Release() noexcept override{auto n=--refs;if(!n)delete this;return n;}
template<class T>struct Ptr{T* p=nullptr;~Ptr(){if(p)p->Release();}T* operator->()const{return p;}T** out(){return &p;}};
class RecycleOnlySink final:public IFileOperationProgressSink {
  HANDLE source;
  int (__cdecl *isCancelled)();
public:
  RecycleOnlySink(HANDLE handle,int (__cdecl *cancel)()):source(handle),isCancelled(cancel){}
  bool recycled=false;
  REFS
  METHOD(QueryInterface,(REFIID iid,void** out)){
    *out=nullptr;
    if(iid!=IID_IUnknown&&iid!=__uuidof(IFileOperationProgressSink))return E_NOINTERFACE;
    *out=static_cast<IFileOperationProgressSink*>(this);AddRef();return S_OK;
  }
  METHOD(StartOperations,()){return S_OK;}
  METHOD(FinishOperations,(HRESULT)){return S_OK;}
  METHOD(PreRenameItem,(DWORD,IShellItem*,LPCWSTR)){return S_OK;}
  METHOD(PostRenameItem,(DWORD,IShellItem*,LPCWSTR,HRESULT,IShellItem*)){return S_OK;}
  METHOD(PreMoveItem,(DWORD,IShellItem*,IShellItem*,LPCWSTR)){return S_OK;}
  METHOD(PostMoveItem,(DWORD,IShellItem*,IShellItem*,LPCWSTR,HRESULT,IShellItem*)){return S_OK;}
  METHOD(PreCopyItem,(DWORD,IShellItem*,IShellItem*,LPCWSTR)){return S_OK;}
  METHOD(PostCopyItem,(DWORD,IShellItem*,IShellItem*,LPCWSTR,HRESULT,IShellItem*)){return S_OK;}
  METHOD(PreDeleteItem,(DWORD flags,IShellItem* item)){
    if(!item||isCancelled()||!(flags&TSF_DELETE_RECYCLE_IF_POSSIBLE))return E_ABORT;
    PWSTR path=nullptr;
    if(FAILED(item->GetDisplayName(SIGDN_FILESYSPATH,&path)))return E_ABORT;
    const HANDLE current=CreateFileW(path,FILE_READ_ATTRIBUTES,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,
      nullptr,OPEN_EXISTING,FILE_FLAG_OPEN_REPARSE_POINT,nullptr);
    CoTaskMemFree(path);
    if(current==INVALID_HANDLE_VALUE)return E_ABORT;
    BY_HANDLE_FILE_INFORMATION original{},selected{};
    const bool same=GetFileInformationByHandle(source,&original)&&GetFileInformationByHandle(current,&selected)&&
      !(selected.dwFileAttributes&(FILE_ATTRIBUTE_DIRECTORY|FILE_ATTRIBUTE_REPARSE_POINT))&&
      (original.nFileIndexHigh||original.nFileIndexLow)&&original.dwVolumeSerialNumber==selected.dwVolumeSerialNumber&&
      original.nFileIndexHigh==selected.nFileIndexHigh&&original.nFileIndexLow==selected.nFileIndexLow;
    CloseHandle(current);
    return same&&!isCancelled()?S_OK:E_ABORT;
  }
  METHOD(PostDeleteItem,(DWORD flags,IShellItem*,HRESULT result,IShellItem* destination)){
    recycled=(flags&TSF_DELETE_RECYCLE_IF_POSSIBLE)&&SUCCEEDED(result)&&destination;
    return S_OK;
  }
  METHOD(PreNewItem,(DWORD,IShellItem*,LPCWSTR)){return S_OK;}
  METHOD(PostNewItem,(DWORD,IShellItem*,LPCWSTR,LPCWSTR,DWORD,HRESULT,IShellItem*)){return S_OK;}
  METHOD(UpdateProgress,(UINT,UINT)){return S_OK;}
  METHOD(ResetTimer,()){return S_OK;}
  METHOD(PauseTimer,()){return S_OK;}
  METHOD(ResumeTimer,()){return S_OK;}
};
API int __cdecl NzRecycleArchive(const wchar_t* path,HANDLE source,int (__cdecl *isCancelled)()){
  const HRESULT initialized=CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED);
  if(FAILED(initialized))return initialized;
  struct UninitializeApartment{~UninitializeApartment(){CoUninitialize();}} uninitialize;
  Ptr<IFileOperation> operation;
  HRESULT hr=CoCreateInstance(__uuidof(FileOperation),nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(operation.out()));
  if(FAILED(hr))return hr;
  hr=operation->SetOperationFlags(FOF_SILENT|FOF_NOERRORUI|FOF_NOCONFIRMATION|
    FOFX_RECYCLEONDELETE|FOFX_EARLYFAILURE|FOFX_ADDUNDORECORD);
  if(FAILED(hr))return hr;
  Ptr<IShellItem> item;
  hr=SHCreateItemFromParsingName(path,nullptr,IID_PPV_ARGS(item.out()));
  if(FAILED(hr))return hr;
  // Capture the original Shell item ID while the archive is still in its folder.
  PIDLIST_ABSOLUTE sourceId=nullptr;
  SHGetIDListFromObject(item.p,&sourceId);
  const std::unique_ptr<ITEMIDLIST_ABSOLUTE,decltype(&CoTaskMemFree)> originalItem(sourceId,CoTaskMemFree);
  Ptr<RecycleOnlySink> sink;sink.p=new(std::nothrow) RecycleOnlySink(source,isCancelled);
  if(!sink.p)return E_OUTOFMEMORY;
  if(FAILED(hr=operation->DeleteItem(item.p,sink.p)))return hr;
  if(FAILED(hr=operation->PerformOperations()))return hr;
  BOOL aborted=FALSE;
  if(FAILED(hr=operation->GetAnyOperationsAborted(&aborted)))return hr;
  if(aborted||!sink->recycled)return E_ABORT;
  if(originalItem)SHChangeNotify(SHCNE_DELETE,SHCNF_IDLIST|SHCNF_FLUSH,originalItem.get(),nullptr);
  else SHChangeNotify(SHCNE_DELETE,SHCNF_PATHW|SHCNF_FLUSH,path,nullptr);
  return S_OK;
}
struct Variant{PROPVARIANT v{};~Variant(){PropVariantClear(&v);}};
struct Status {
  Progress progress;void* context;std::wstring password;UInt64 total=0;bool passwordAsked=false;
  Status(const wchar_t* pw,Progress cb,void* ctx):progress(cb),context(ctx),password(pw?pw:L""){}
  HRESULT report(UInt64 done){return progress&&progress(total,done,context)?E_ABORT:S_OK;}
  HRESULT getPassword(BSTR* pw){passwordAsked=true;if(password.empty())return PasswordRequired;*pw=SysAllocString(password.c_str());return *pw?S_OK:E_OUTOFMEMORY;}
};
class Input final:public IInStream {
  HANDLE file;
public:
  explicit Input(const wchar_t* path):file(CreateFileW(path,GENERIC_READ,FILE_SHARE_READ,nullptr,OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL,nullptr)){}
  ~Input(){if(file!=INVALID_HANDLE_VALUE)CloseHandle(file);}
  bool valid()const{return file!=INVALID_HANDLE_VALUE;}
  REFS
  METHOD(QueryInterface,(REFIID iid,void** out)){*out=nullptr;if(iid==IID_IUnknown||iid==IID_ISequentialInStream||iid==IID_IInStream)*out=static_cast<IInStream*>(this);if(!*out)return E_NOINTERFACE;AddRef();return S_OK;}
  METHOD(Read,(void* data,UInt32 size,UInt32* processed)){DWORD read=0;const BOOL ok=ReadFile(file,data,size,&read,nullptr);if(processed)*processed=read;return ok?S_OK:HRESULT_FROM_WIN32(GetLastError());}
  METHOD(Seek,(Int64 offset,UInt32 origin,UInt64* pos)){LARGE_INTEGER move{},result{};move.QuadPart=offset;if(!SetFilePointerEx(file,move,&result,origin))return HRESULT_FROM_WIN32(GetLastError());if(pos)*pos=result.QuadPart;return S_OK;}
};
static std::wstring volumePath(const std::wstring& base,UInt64 index){
  auto number=std::to_wstring(index+1);return base+L"."+std::wstring(number.size()<3?3-number.size():0,L'0')+number;
}
// A seekable logical stream: 7z rewrites its header after writing the payload.
// Only one volume handle is kept open, even for very large volume sets.
class VolumeOutput final:public IOutStream {
  std::wstring base;UInt64 cap,position=0,length=0,count=0,current=UINT64_MAX;HANDLE file=INVALID_HANDLE_VALUE;
  HRESULT select(UInt64 index){
    if(current==index)return S_OK;
    if(file!=INVALID_HANDLE_VALUE){CloseHandle(file);file=INVALID_HANDLE_VALUE;current=UINT64_MAX;}
    while(count<=index){auto path=volumePath(base,count);HANDLE created=CreateFileW(path.c_str(),GENERIC_WRITE,0,nullptr,CREATE_NEW,FILE_ATTRIBUTE_NORMAL,nullptr);if(created==INVALID_HANDLE_VALUE)return HRESULT_FROM_WIN32(GetLastError());CloseHandle(created);++count;}
    file=CreateFileW(volumePath(base,index).c_str(),GENERIC_WRITE,0,nullptr,OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL,nullptr);
    if(file==INVALID_HANDLE_VALUE)return HRESULT_FROM_WIN32(GetLastError());current=index;return S_OK;
  }
public:
  VolumeOutput(const wchar_t* path,UInt64 size):base(path),cap(size){}
  ~VolumeOutput(){if(file!=INVALID_HANDLE_VALUE)CloseHandle(file);}
  REFS
  METHOD(QueryInterface,(REFIID iid,void** out)){*out=nullptr;if(iid==IID_IUnknown||iid==IID_ISequentialOutStream||iid==IID_IOutStream)*out=static_cast<IOutStream*>(this);if(!*out)return E_NOINTERFACE;AddRef();return S_OK;}
  METHOD(Write,(const void* data,UInt32 size,UInt32* processed)){
    if(processed)*processed=0;if(size>INT64_MAX-position)return E_INVALIDARG;
    auto bytes=static_cast<const BYTE*>(data);UInt32 done=0;
    while(done<size){HRESULT hr=select(position/cap);if(FAILED(hr))return hr;LARGE_INTEGER offset{};offset.QuadPart=position%cap;if(!SetFilePointerEx(file,offset,nullptr,FILE_BEGIN))return HRESULT_FROM_WIN32(GetLastError());DWORD n=0,chunk=static_cast<DWORD>(std::min<UInt64>(size-done,cap-position%cap));if(!WriteFile(file,bytes+done,chunk,&n,nullptr))return HRESULT_FROM_WIN32(GetLastError());if(n!=chunk)return E_FAIL;position+=n;done+=n;length=std::max(length,position);if(processed)*processed=done;}
    return S_OK;
  }
  METHOD(Seek,(Int64 offset,UInt32 origin,UInt64* pos)){
    UInt64 start=origin==FILE_BEGIN?0:origin==FILE_CURRENT?position:length;if(origin>FILE_END)return E_INVALIDARG;
    if(offset<0){UInt64 distance=UInt64(-(offset+1))+1;if(distance>start)return E_INVALIDARG;position=start-distance;}
    else{if(UInt64(offset)>INT64_MAX-start)return E_INVALIDARG;position=start+offset;}
    if(pos)*pos=position;return S_OK;
  }
  METHOD(SetSize,(UInt64 size)){
    if(size>INT64_MAX)return E_INVALIDARG;UInt64 needed=size?((size-1)/cap+1):1;
    for(UInt64 index=0;index<needed;++index){HRESULT hr=select(index);if(FAILED(hr))return hr;LARGE_INTEGER end{};end.QuadPart=index+1<needed?cap:size-index*cap;if(!SetFilePointerEx(file,end,nullptr,FILE_BEGIN)||!SetEndOfFile(file))return HRESULT_FROM_WIN32(GetLastError());}
    if(file!=INVALID_HANDLE_VALUE){CloseHandle(file);file=INVALID_HANDLE_VALUE;current=UINT64_MAX;}
    while(count>needed){if(!DeleteFileW(volumePath(base,count-1).c_str()))return HRESULT_FROM_WIN32(GetLastError());--count;}length=size;return S_OK;
  }
};
class VolumeInput final:public IInStream {
  std::wstring base;std::vector<UInt64> ends;UInt64 position=0,current=UINT64_MAX;HANDLE file=INVALID_HANDLE_VALUE;
public:
  explicit VolumeInput(const wchar_t* path):base(path){
    base.resize(base.size()-4);
    for(UInt64 index=0;;++index){WIN32_FILE_ATTRIBUTE_DATA info{};if(!GetFileAttributesExW(volumePath(base,index).c_str(),GetFileExInfoStandard,&info))break;
      UInt64 size=(UInt64(info.nFileSizeHigh)<<32)|info.nFileSizeLow;if(!size||size>INT64_MAX-(ends.empty()?0:ends.back()))break;ends.push_back(size+(ends.empty()?0:ends.back()));}
  }
  ~VolumeInput(){if(file!=INVALID_HANDLE_VALUE)CloseHandle(file);}
  REFS
  METHOD(QueryInterface,(REFIID iid,void** out)){*out=nullptr;if(iid==IID_IUnknown||iid==IID_ISequentialInStream||iid==IID_IInStream)*out=static_cast<IInStream*>(this);if(!*out)return E_NOINTERFACE;AddRef();return S_OK;}
  METHOD(Read,(void* data,UInt32 size,UInt32* processed)){
    if(processed)*processed=0;UInt32 done=0;
    while(done<size&&!ends.empty()&&position<ends.back()){
      auto index=static_cast<UInt64>(std::upper_bound(ends.begin(),ends.end(),position)-ends.begin());
      if(current!=index){if(file!=INVALID_HANDLE_VALUE)CloseHandle(file);file=CreateFileW(volumePath(base,index).c_str(),GENERIC_READ,FILE_SHARE_READ,nullptr,OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL,nullptr);current=index;if(file==INVALID_HANDLE_VALUE)return HRESULT_FROM_WIN32(GetLastError());}
      LARGE_INTEGER offset{};offset.QuadPart=position-(index?ends[index-1]:0);if(!SetFilePointerEx(file,offset,nullptr,FILE_BEGIN))return HRESULT_FROM_WIN32(GetLastError());
      DWORD n=0,chunk=static_cast<DWORD>(std::min<UInt64>(size-done,ends[index]-position));if(!ReadFile(file,static_cast<BYTE*>(data)+done,chunk,&n,nullptr))return HRESULT_FROM_WIN32(GetLastError());if(!n)return DataInvalid;position+=n;done+=n;if(processed)*processed=done;
    }return S_OK;
  }
  METHOD(Seek,(Int64 offset,UInt32 origin,UInt64* pos)){
    UInt64 start=origin==FILE_BEGIN?0:origin==FILE_CURRENT?position:(ends.empty()?0:ends.back());if(origin>FILE_END)return E_INVALIDARG;
    if(offset<0){UInt64 distance=UInt64(-(offset+1))+1;if(distance>start)return E_INVALIDARG;position=start-distance;}
    else{if(UInt64(offset)>INT64_MAX-start)return E_INVALIDARG;position=start+offset;}if(pos)*pos=position;return S_OK;
  }
};
class Output final:public IOutStream {
  HANDLE file=INVALID_HANDLE_VALUE;
public:
  std::vector<unsigned char> bytes;UInt64 limit,written=0;bool memory,discard;
  Output(const wchar_t* path,UInt64 cap,bool discardOutput=false):limit(cap),memory(!path&&!discardOutput),discard(discardOutput){if(path)file=CreateFileW(path,GENERIC_WRITE,0,nullptr,CREATE_NEW,FILE_ATTRIBUTE_NORMAL,nullptr);}
  ~Output(){closeFile();}
  HRESULT closeFile() noexcept {
    if(file==INVALID_HANDLE_VALUE)return S_OK;
    if(!CloseHandle(file))return HRESULT_FROM_WIN32(GetLastError());
    file=INVALID_HANDLE_VALUE;
    return S_OK;
  }
  bool valid()const{return memory||discard||file!=INVALID_HANDLE_VALUE;}
  HRESULT setModifiedTime(UInt64 value){if(!value)return S_OK;FILETIME time{DWORD(value),DWORD(value>>32)};return SetFileTime(file,nullptr,nullptr,&time)?S_OK:HRESULT_FROM_WIN32(GetLastError());}
  REFS
  METHOD(QueryInterface,(REFIID iid,void** out)){*out=nullptr;if(iid==IID_IUnknown||iid==IID_ISequentialOutStream||iid==IID_IOutStream)*out=static_cast<IOutStream*>(this);if(!*out)return E_NOINTERFACE;AddRef();return S_OK;}
  METHOD(Write,(const void* data,UInt32 size,UInt32* processed)){if(processed)*processed=0;if(written>limit||size>limit-written)return SizeLimit;try{if(memory){const auto p=static_cast<const unsigned char*>(data);bytes.insert(bytes.end(),p,p+size);}else if(!discard){DWORD n=0;if(!WriteFile(file,data,size,&n,nullptr))return HRESULT_FROM_WIN32(GetLastError());if(n!=size)return E_FAIL;}written+=size;if(processed)*processed=size;return S_OK;}catch(...){return E_OUTOFMEMORY;}}
  METHOD(Seek,(Int64 offset,UInt32 origin,UInt64* pos)){if(memory||discard)return E_NOTIMPL;LARGE_INTEGER move{},result{};move.QuadPart=offset;if(!SetFilePointerEx(file,move,&result,origin))return HRESULT_FROM_WIN32(GetLastError());if(pos)*pos=result.QuadPart;return S_OK;}
  METHOD(SetSize,(UInt64 size)){if(memory||discard)return E_NOTIMPL;LARGE_INTEGER zero{},old{},target{};target.QuadPart=size;if(!SetFilePointerEx(file,zero,&old,FILE_CURRENT)||!SetFilePointerEx(file,target,nullptr,FILE_BEGIN)||!SetEndOfFile(file)||!SetFilePointerEx(file,old,nullptr,FILE_BEGIN))return HRESULT_FROM_WIN32(GetLastError());return S_OK;}
};
class OpenCallback final:public IArchiveOpenCallback,public ICryptoGetTextPassword {
  Status& status;
public:
  explicit OpenCallback(Status& s):status(s){}
  REFS
  METHOD(QueryInterface,(REFIID iid,void** out)){*out=nullptr;if(iid==IID_IUnknown||iid==IID_IArchiveOpenCallback)*out=static_cast<IArchiveOpenCallback*>(this);else if(iid==IID_ICryptoGetTextPassword)*out=static_cast<ICryptoGetTextPassword*>(this);if(!*out)return E_NOINTERFACE;AddRef();return S_OK;}
  METHOD(SetTotal,(const UInt64*,const UInt64* bytes)){if(bytes)status.total=*bytes;return status.report(0);}
  METHOD(SetCompleted,(const UInt64*,const UInt64* bytes)){return status.report(bytes?*bytes:0);}
  METHOD(CryptoGetTextPassword,(BSTR* pw)){return status.getPassword(pw);}
};
struct Archive {
  Ptr<IInArchive> archive;Ptr<IInStream> input;Status status;
  static constexpr BYTE Rar4Handler=0x03;
  static constexpr BYTE CpioHandler=0xED;
  static constexpr BYTE TarHandler=0xEE;
  UInt32 formatIndex=0;
  bool usesDotRoot=false;
  bool isRar4=false;
  std::wstring fileName;
  Archive(const wchar_t* pw,Progress cb,void* ctx):status(pw,cb,ctx){}
  ~Archive(){if(archive.p)archive->Close();}
  HRESULT open(const wchar_t* path,bool tarOnly=false){
    if(!createObject)return E_UNEXPECTED;
    std::wstring name=path;bool split=name.size()>4&&name.substr(name.size()-4)==L".001";
    if(split)input.p=new VolumeInput(path);else{auto stream=new Input(path);input.p=stream;if(!stream->valid())return HRESULT_FROM_WIN32(GetLastError());}
    using Count=HRESULT(WINAPI*)(UInt32*);auto countFn=reinterpret_cast<Count>(GetProcAddress(engine,"GetNumberOfFormats"));UInt32 count=0;HRESULT result=countFn(&count);if(FAILED(result))return result;
    std::vector<UInt32> order;std::wstring ext=path;auto dot=ext.find_last_of(L'.');ext=dot==std::wstring::npos?L"":ext.substr(dot+1);std::transform(ext.begin(),ext.end(),ext.begin(),::towlower);
    for(UInt32 i=0;i<count;i++){Variant v;getHandlerProp(i,NArchive::NHandlerPropID::kExtension,&v.v);bool match=false;if(v.v.vt==VT_BSTR){std::wstring exts=v.v.bstrVal;size_t start=0;while(start<exts.size()){auto end=exts.find(L' ',start);if(exts.substr(start,end==std::wstring::npos?end:end-start)==ext){match=true;break;}if(end==std::wstring::npos)break;start=end+1;}}if(match)order.insert(order.begin(),i);else order.push_back(i);}
    if(split){order.clear();ext=name.substr(0,name.size()-4);auto dot=ext.find_last_of(L'.');ext=dot==std::wstring::npos?L"":ext.substr(dot+1);std::transform(ext.begin(),ext.end(),ext.begin(),::towlower);for(UInt32 i=0;i<count;i++){Variant v;getHandlerProp(i,NArchive::NHandlerPropID::kExtension,&v.v);std::wstring exts=v.v.vt==VT_BSTR?v.v.bstrVal:L"";if(exts==L"001")continue;if((L" "+exts+L" ").find(L" "+ext+L" ")!=std::wstring::npos)order.insert(order.begin(),i);else order.push_back(i);}}
    Ptr<OpenCallback> callback;callback.p=new OpenCallback(status);
    const auto separator=name.find_last_of(L"\\/");
    fileName=separator==std::wstring::npos?name:name.substr(separator+1);
    if(split)fileName.resize(fileName.size()-4);
    for(auto i:order){
      if(FAILED(status.report(0)))return E_ABORT;
      Variant v;
      if(FAILED(getHandlerProp(i,NArchive::NHandlerPropID::kClassID,&v.v))||v.v.vt!=VT_BSTR||SysStringByteLen(v.v.bstrVal)!=sizeof(GUID))continue;
      GUID id;memcpy(&id,v.v.bstrVal,sizeof(id));
      const bool candidateIsTar=id.Data4[5]==TarHandler;
      if(tarOnly&&!candidateIsTar)continue;
      Ptr<IInArchive> candidate;
      if(FAILED(createObject(&id,&IID_IInArchive,reinterpret_cast<void**>(candidate.out()))))continue;
      input->Seek(0,FILE_BEGIN,nullptr);
      const UInt64 check=1<<23;
      result=candidate->Open(input.p,&check,callback.p);
      if(result==S_OK){
        archive.p=candidate.p;candidate.p=nullptr;formatIndex=i;
        usesDotRoot=candidateIsTar||id.Data4[5]==CpioHandler;
        isRar4=id.Data4[5]==Rar4Handler;
        return S_OK;
      }
      candidate->Close();
      if(status.passwordAsked)return PasswordRequired;
    }
    errorText=L"Unsupported or damaged archive";return DataInvalid;
  }
  HRESULT itemPath(UInt32 index,std::wstring& path) const {
    Variant name;
    const HRESULT hr=archive->GetProperty(index,kpidPath,&name.v);
    if(FAILED(hr))return hr;
    if(name.v.vt==VT_BSTR&&name.v.bstrVal&&*name.v.bstrVal){
      path=name.v.bstrVal;
      if(usesDotRoot){
        size_t start=0;
        while(path.compare(start,2,L"./")==0||path.compare(start,2,L".\\")==0)start+=2;
        path.erase(0,start);
      }
      return S_OK;
    }

    Variant directory;
    archive->GetProperty(index,kpidIsDir,&directory.v);
    if(directory.v.vt==VT_BOOL&&directory.v.boolVal==VARIANT_TRUE){
      path=name.v.vt==VT_BSTR?L"":L"content";
      return S_OK;
    }

    // Match 7-Zip's default naming for entries without a stored path.
    // Handler extension pairs include tgz -> .tar, tbz2 -> .tar and txz -> .tar.
    const auto dot=fileName.find_last_of(L'.');
    const auto extension=dot==std::wstring::npos?L"":fileName.substr(dot+1);
    Variant extensions,addedExtensions;
    getHandlerProp(formatIndex,NArchive::NHandlerPropID::kExtension,&extensions.v);
    getHandlerProp(formatIndex,NArchive::NHandlerPropID::kAddExtension,&addedExtensions.v);
    std::wistringstream exts(extensions.v.vt==VT_BSTR&&extensions.v.bstrVal?extensions.v.bstrVal:L"");
    std::wistringstream additions(addedExtensions.v.vt==VT_BSTR&&addedExtensions.v.bstrVal?addedExtensions.v.bstrVal:L"");
    std::wstring firstAddition,addition,formatExtension;
    bool first=true;
    while(exts>>formatExtension){
      addition.clear();
      additions>>addition;
      if(addition==L"*")addition.clear();
      if(first){firstAddition=addition;first=false;}
      if(_wcsicmp(formatExtension.c_str(),extension.c_str())==0)break;
    }
    if(!exts)addition=firstAddition;
    if(dot!=std::wstring::npos&&dot>0)path=fileName.substr(0,dot)+addition;
    else path=fileName+(addition.empty()?L"~":addition);
    const auto last=path.find_last_not_of(L" \t\r\n");
    path.resize(last==std::wstring::npos?0:last+1);

    Variant itemExtension;
    if(SUCCEEDED(archive->GetProperty(index,kpidExtension,&itemExtension.v))&&
        itemExtension.v.vt==VT_BSTR&&itemExtension.v.bstrVal&&*itemExtension.v.bstrVal)
      path+=std::wstring(L".")+itemExtension.v.bstrVal;
    if(path.empty())path=L"content";
    return S_OK;
  }
};
std::wstring quote(const wchar_t* s){std::wstring out=L"\"";for(;*s;s++){switch(*s){case L'"':out+=L"\\\"";break;case L'\\':out+=L"\\\\";break;case L'\n':out+=L"\\n";break;case L'\r':out+=L"\\r";break;case L'\t':out+=L"\\t";break;default:if(*s<32){wchar_t b[8];swprintf_s(b,L"\\u%04x",unsigned(*s));out+=b;}else out+=*s;}}return out+L"\"";}
std::wstring quote(const std::wstring& s){return quote(s.c_str());}
UInt64 number(const PROPVARIANT& v){return v.vt==VT_UI8?v.uhVal.QuadPart:v.vt==VT_UI4?v.ulVal:0;}
std::wstring propText(const PROPVARIANT& v){
  if(v.vt==VT_BSTR)return v.bstrVal?std::wstring(v.bstrVal):L"";
  if(v.vt==VT_BOOL)return v.boolVal==VARIANT_TRUE?L"true":L"false";
  if(v.vt==VT_UI8||v.vt==VT_UI4)return std::to_wstring(number(v));
  if(v.vt==VT_UI2)return std::to_wstring(v.uiVal);
  if(v.vt==VT_UI1)return std::to_wstring(v.bVal);
  if(v.vt==VT_I8)return std::to_wstring(v.hVal.QuadPart);
  if(v.vt==VT_I4)return std::to_wstring(v.lVal);
  if(v.vt==VT_I2)return std::to_wstring(v.iVal);
  if(v.vt==VT_I1)return std::to_wstring(v.cVal);
  return L"";
}
std::wstring jsonText(const PROPVARIANT& v){return v.vt==VT_EMPTY?L"null":quote(propText(v));}
bool propBool(const PROPVARIANT& v){return v.vt==VT_BOOL&&v.boolVal!=VARIANT_FALSE;}
static bool archiveLink(IInArchive* archive,UInt32 index){
  Variant link,hard,attributes,posix;
  archive->GetProperty(index,kpidSymLink,&link.v);archive->GetProperty(index,kpidHardLink,&hard.v);
  archive->GetProperty(index,kpidAttrib,&attributes.v);archive->GetProperty(index,kpidPosixAttrib,&posix.v);
  const UInt64 flags=number(attributes.v),mode=number(posix.v);
  return link.v.vt==VT_BSTR||hard.v.vt==VT_BSTR||(flags&FILE_ATTRIBUTE_REPARSE_POINT)||((flags>>16)&0xF000)==0xA000||(mode&0xF000)==0xA000;
}
class ExtractCallback final:public IArchiveExtractCallback,public ICryptoGetTextPassword {
  Status& status;Output* output;
public:
  HRESULT result=S_OK;
  ExtractCallback(Status& s,Output* o):status(s),output(o){}
  REFS
  METHOD(QueryInterface,(REFIID iid,void** out)){*out=nullptr;if(iid==IID_IUnknown||iid==IID_IArchiveExtractCallback||iid==IID_IProgress)*out=static_cast<IArchiveExtractCallback*>(this);else if(iid==IID_ICryptoGetTextPassword)*out=static_cast<ICryptoGetTextPassword*>(this);if(!*out)return E_NOINTERFACE;AddRef();return S_OK;}
  METHOD(SetTotal,(UInt64 value)){status.total=value;return status.report(0);}
  METHOD(SetCompleted,(const UInt64* value)){return status.report(value?*value:0);}
  METHOD(GetStream,(UInt32,ISequentialOutStream** stream,Int32 mode)){*stream=nullptr;if(mode==NArchive::NExtract::NAskMode::kExtract&&output){output->AddRef();*stream=output;}return status.report(0);}
  METHOD(PrepareOperation,(Int32)){return S_OK;}
  METHOD(SetOperationResult,(Int32 r)){if(r!=NArchive::NExtract::NOperationResult::kOK)result=(r==NArchive::NExtract::NOperationResult::kWrongPassword||status.passwordAsked)?PasswordRequired:DataInvalid;return result;}
  METHOD(CryptoGetTextPassword,(BSTR* pw)){return status.getPassword(pw);}
};
struct BatchItem{std::wstring path;UInt64 limit,modifiedTime;};
class BatchExtractCallback final:public IArchiveExtractCallback,public ICryptoGetTextPassword {
  Status& status;const std::unordered_map<UInt32,BatchItem>& items;ExtractItem itemCallback;void* context;
  UInt64 remaining;
  Output* output=nullptr;UInt32 current=0;UInt64 modifiedTime=0;bool extracting=false;
  HRESULT closeOutput() noexcept {
    if(!output)return S_OK;
    const HRESULT hr=output->closeFile();
    output->Release();
    output=nullptr;
    return hr;
  }
public:
  HRESULT result=S_OK;
  BatchExtractCallback(Status& s,const std::unordered_map<UInt32,BatchItem>& i,ExtractItem cb,void* ctx,UInt64 maxTotal):status(s),items(i),itemCallback(cb),context(ctx),remaining(maxTotal){}
  ~BatchExtractCallback(){closeOutput();}
  REFS
  METHOD(QueryInterface,(REFIID iid,void** out)){*out=nullptr;if(iid==IID_IUnknown||iid==IID_IArchiveExtractCallback||iid==IID_IProgress)*out=static_cast<IArchiveExtractCallback*>(this);else if(iid==IID_ICryptoGetTextPassword)*out=static_cast<ICryptoGetTextPassword*>(this);if(!*out)return E_NOINTERFACE;AddRef();return S_OK;}
  METHOD(SetTotal,(UInt64 value)){status.total=value;return status.report(0);}
  METHOD(SetCompleted,(const UInt64* value)){return status.report(value?*value:0);}
  METHOD(GetStream,(UInt32 index,ISequentialOutStream** stream,Int32 mode)){
    const HRESULT closeResult=closeOutput();
    extracting=false;*stream=nullptr;
    if(FAILED(closeResult))return closeResult;
    if(mode!=NArchive::NExtract::NAskMode::kExtract)return S_OK;
    auto found=items.find(index);if(found==items.end())return E_INVALIDARG;
    HRESULT hr=status.report(0);if(FAILED(hr))return hr;
    hr=itemCallback(index,0,context);if(hr==S_FALSE)return S_OK;if(FAILED(hr))return hr;
    output=new(std::nothrow) Output(found->second.path.c_str(),std::min(found->second.limit,remaining));if(!output)return E_OUTOFMEMORY;
    if(!output->valid())return HRESULT_FROM_WIN32(GetLastError());
    current=index;modifiedTime=found->second.modifiedTime;extracting=true;output->AddRef();*stream=output;return S_OK;
  }
  METHOD(PrepareOperation,(Int32)){return S_OK;}
  METHOD(SetOperationResult,(Int32 value)){
    // Set timestamps through the already-open handle, avoiding another file open
    // (and filesystem/security-filter work) for every extracted item.
    HRESULT timeResult=S_OK;
    if(value==NArchive::NExtract::NOperationResult::kOK&&extracting&&output){
      remaining-=output->written;
      timeResult=output->setModifiedTime(modifiedTime);
    }
    // A decoder can retain its stream reference until SetOperationResult returns.
    // Close the file before the commit callback reopens or moves it.
    const HRESULT closeResult=closeOutput();
    if(value!=NArchive::NExtract::NOperationResult::kOK)return result=(value==NArchive::NExtract::NOperationResult::kWrongPassword||status.passwordAsked)?PasswordRequired:DataInvalid;
    if(FAILED(timeResult))return result=timeResult;
    if(FAILED(closeResult))return result=closeResult;
    if(extracting){extracting=false;HRESULT hr=itemCallback(current,1,context);if(FAILED(hr))result=hr;return hr;}
    return S_OK;
  }
  METHOD(CryptoGetTextPassword,(BSTR* pw)){return status.getPassword(pw);}
};
struct DragItem{UInt32 index;std::wstring path;bool directory;UInt64 limit;};
static bool ensureDirectory(const std::wstring& value){
  if(value.empty())return false;
  DWORD attributes=GetFileAttributesW(value.c_str());
  if(attributes!=INVALID_FILE_ATTRIBUTES)return (attributes&FILE_ATTRIBUTE_DIRECTORY)!=0;
  size_t end=value.size();while(end>3&&(value[end-1]==L'\\'||value[end-1]==L'/'))--end;
  std::wstring path=value.substr(0,end);size_t slash=path.find_last_of(L"\\/");
  if(slash==std::wstring::npos)return false;
  std::wstring parent;
  if(slash==2&&path.size()>2&&path[1]==L':')parent=path.substr(0,3);
  else if(slash==0)parent=path.substr(0,1);
  else parent=path.substr(0,slash);
  if(parent==path||!ensureDirectory(parent))return false;
  if(CreateDirectoryW(path.c_str(),nullptr))return true;
  return GetLastError()==ERROR_ALREADY_EXISTS&&(GetFileAttributesW(path.c_str())&FILE_ATTRIBUTE_DIRECTORY)!=0;
}
static bool isWithinDirectory(const std::wstring& root,const std::wstring& path){
  size_t length=root.size();while(length>3&&(root[length-1]==L'\\'||root[length-1]==L'/'))--length;
  if(path.size()<=length||_wcsnicmp(root.c_str(),path.c_str(),length)!=0)return false;
  return path[length]==L'\\'||path[length]==L'/';
}
static HRESULT makeDropFiles(const std::vector<std::wstring>& paths,STGMEDIUM* medium){
  try{
    size_t chars=1;for(const auto& path:paths){if(path.size()>SIZE_MAX-chars-1)return E_OUTOFMEMORY;chars+=path.size()+1;}
    const SIZE_T bytes=sizeof(DROPFILES)+chars*sizeof(wchar_t);
    HGLOBAL global=GlobalAlloc(GMEM_MOVEABLE|GMEM_ZEROINIT,bytes);if(!global)return E_OUTOFMEMORY;
    auto drop=static_cast<DROPFILES*>(GlobalLock(global));if(!drop){GlobalFree(global);return E_OUTOFMEMORY;}
    drop->pFiles=sizeof(DROPFILES);drop->fWide=TRUE;
    auto destination=reinterpret_cast<wchar_t*>(reinterpret_cast<BYTE*>(drop)+sizeof(DROPFILES));
    for(const auto& path:paths){memcpy(destination,path.c_str(),path.size()*sizeof(wchar_t));destination+=path.size()+1;}
    *destination=L'\0';GlobalUnlock(global);medium->tymed=TYMED_HGLOBAL;medium->hGlobal=global;medium->pUnkForRelease=nullptr;return S_OK;
  }catch(...){return E_OUTOFMEMORY;}
}
class DragExtractCallback final:public IArchiveExtractCallback,public ICryptoGetTextPassword {
  Status& status;std::unordered_map<UInt32,DragItem>& items;std::vector<Output*> outputs;
public:
  HRESULT result=S_OK;
  DragExtractCallback(Status& s,std::unordered_map<UInt32,DragItem>& i):status(s),items(i){}
  ~DragExtractCallback(){for(auto output:outputs)output->Release();}
  REFS
  METHOD(QueryInterface,(REFIID iid,void** out)){*out=nullptr;if(iid==IID_IUnknown||iid==IID_IArchiveExtractCallback||iid==IID_IProgress)*out=static_cast<IArchiveExtractCallback*>(this);else if(iid==IID_ICryptoGetTextPassword)*out=static_cast<ICryptoGetTextPassword*>(this);if(!*out)return E_NOINTERFACE;AddRef();return S_OK;}
  METHOD(SetTotal,(UInt64 value)){status.total=value;return status.report(0);}
  METHOD(SetCompleted,(const UInt64* value)){return status.report(value?*value:0);}
  METHOD(GetStream,(UInt32 index,ISequentialOutStream** stream,Int32 mode)){
    *stream=nullptr;if(mode!=NArchive::NExtract::NAskMode::kExtract)return S_OK;
    auto found=items.find(index);if(found==items.end())return E_INVALIDARG;
    if(found->second.directory)return S_OK;
    HRESULT progressResult=status.report(0);if(FAILED(progressResult))return progressResult;
    auto output=new(std::nothrow) Output(found->second.path.c_str(),found->second.limit);if(!output)return E_OUTOFMEMORY;
    if(!output->valid()){HRESULT hr=HRESULT_FROM_WIN32(GetLastError());output->Release();return hr;}
    try{outputs.push_back(output);}catch(...){output->Release();return E_OUTOFMEMORY;}
    output->AddRef();*stream=output;return S_OK;
  }
  METHOD(PrepareOperation,(Int32)){return S_OK;}
  METHOD(SetOperationResult,(Int32 value)){if(value!=NArchive::NExtract::NOperationResult::kOK)result=(value==NArchive::NExtract::NOperationResult::kWrongPassword||status.passwordAsked)?PasswordRequired:DataInvalid;return result;}
  METHOD(CryptoGetTextPassword,(BSTR* pw)){return status.getPassword(pw);}
};
class DragDataObject final:public IDataObject {
  std::atomic<ULONG> refs{1};
  std::wstring archivePath,password,tempPath;std::vector<UInt32> indices;std::vector<std::wstring> outputPaths,rootPaths;
  Progress progress;void* context;bool dropCommitted=false,prepared=false,frameworkDrag;HRESULT preparationResult=S_OK;
  using IsolatedPrepare=int(__cdecl*)(void*,Progress,void*);
  IsolatedPrepare isolatedPrepare=nullptr;
  void* isolatedState=nullptr;void(__cdecl* isolatedRelease)(void*)=nullptr;
  HWND owner;std::wstring preparationTitle;std::unordered_map<CLIPFORMAT,STGMEDIUM> shellFormats;
  struct PreparationProgress {
    Progress callback;void* context;Ptr<IProgressDialog> dialog;
    ~PreparationProgress(){if(dialog.p)dialog->StopProgressDialog();}
    static int __cdecl report(UInt64 total,UInt64 done,void* context){
      auto& state=*static_cast<PreparationProgress*>(context);
      if(state.dialog.p){state.dialog->SetProgress64(done,total);if(state.dialog->HasUserCancelled())return 1;}
      return state.callback?state.callback(total,done,state.context):0;
    }
  };
  HRESULT prepare(){
    if(prepared)return preparationResult;prepared=true;preparationResult=E_PENDING;
    try{
      PreparationProgress state{progress,context};
      if(owner&&SUCCEEDED(CoCreateInstance(CLSID_ProgressDialog,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(state.dialog.out())))){
        state.dialog->SetTitle(preparationTitle.c_str());state.dialog->SetLine(1,archivePath.c_str(),TRUE,nullptr);
        state.dialog->StartProgressDialog(owner,nullptr,PROGDLG_AUTOTIME|PROGDLG_NOMINIMIZE,nullptr);
      }
      if(isolatedPrepare){
        HRESULT hr=isolatedPrepare(isolatedState,PreparationProgress::report,&state);
        if(FAILED(hr))return preparationResult=hr;
        for(const auto& root:rootPaths)if(GetFileAttributesW(root.c_str())==INVALID_FILE_ATTRIBUTES)return preparationResult=HRESULT_FROM_WIN32(GetLastError());
        return preparationResult=S_OK;
      }
      Archive a(password.c_str(),PreparationProgress::report,&state);HRESULT hr=a.open(archivePath.c_str());if(FAILED(hr))return preparationResult=hr;
      UInt32 itemCount=0;if(FAILED(hr=a.archive->GetNumberOfItems(&itemCount)))return preparationResult=hr;
      if(indices.empty()||indices.size()!=outputPaths.size()||indices.size()>1000000||rootPaths.empty())return preparationResult=E_INVALIDARG;
      std::unordered_map<UInt32,DragItem> items;items.reserve(indices.size());
      for(size_t i=0;i<indices.size();i++){
        if(indices[i]>=itemCount||!isWithinDirectory(tempPath,outputPaths[i]))return preparationResult=E_INVALIDARG;
        Variant size,directory;a.archive->GetProperty(indices[i],kpidSize,&size.v);a.archive->GetProperty(indices[i],kpidIsDir,&directory.v);
        DragItem item{indices[i],outputPaths[i],propBool(directory.v),std::max<UInt64>(number(size.v),1)};
        if(!items.emplace(item.index,item).second)return preparationResult=E_INVALIDARG;
        const std::wstring directoryPath=item.directory?item.path:item.path.substr(0,item.path.find_last_of(L"\\/"));
        // A file at the archive root has tempPath itself as its parent.
        // Path validation errors must not use a stale (possibly zero) GetLastError.
        if(directoryPath.empty()||(_wcsicmp(tempPath.c_str(),directoryPath.c_str())!=0&&!isWithinDirectory(tempPath,directoryPath)))return preparationResult=E_INVALIDARG;
        if(!ensureDirectory(directoryPath)){DWORD error=GetLastError();return preparationResult=error?HRESULT_FROM_WIN32(error):E_FAIL;}
      }
      for(const auto& root:rootPaths)if(!isWithinDirectory(tempPath,root))return preparationResult=E_INVALIDARG;
      Ptr<DragExtractCallback> callback;callback.p=new DragExtractCallback(a.status,items);
      hr=a.archive->Extract(indices.data(),static_cast<UInt32>(indices.size()),0,callback.p);
      if(FAILED(hr))return preparationResult=a.status.passwordAsked&&hr!=E_ABORT?PasswordRequired:hr;
      if(FAILED(callback->result))return preparationResult=callback->result;
      for(const auto& root:rootPaths){DWORD attributes=GetFileAttributesW(root.c_str());if(attributes==INVALID_FILE_ATTRIBUTES)return preparationResult=HRESULT_FROM_WIN32(GetLastError());}
      return preparationResult=S_OK;
    }catch(...){return preparationResult=E_OUTOFMEMORY;}
  }
public:
  void setIsolatedPrepare(IsolatedPrepare callback,void* state,void(__cdecl* release)(void*)){isolatedPrepare=callback;isolatedState=state;isolatedRelease=release;}
  DragDataObject(const wchar_t* archive,const wchar_t* password,const wchar_t* temp,const UInt32* itemIndices,const wchar_t* const* outputs,UInt32 count,const wchar_t* const* roots,UInt32 rootCount,Progress cb,void* ctx,HWND window=nullptr,const wchar_t* title=L"New7z",bool useFrameworkDrag=false)
    :archivePath(archive),password(password?password:L""),tempPath(temp),indices(itemIndices,itemIndices+count),progress(cb),context(ctx),frameworkDrag(useFrameworkDrag),owner(window),preparationTitle(title?title:L"New7z"){
    outputPaths.reserve(count);for(UInt32 i=0;i<count;i++)outputPaths.emplace_back(outputs[i]);
    rootPaths.reserve(rootCount);for(UInt32 i=0;i<rootCount;i++)rootPaths.emplace_back(roots[i]);
  }
  ~DragDataObject(){for(auto& item:shellFormats)ReleaseStgMedium(&item.second);if(isolatedRelease)isolatedRelease(isolatedState);}
  ULONG STDMETHODCALLTYPE AddRef() noexcept override{return ++refs;}
  ULONG STDMETHODCALLTYPE Release() noexcept override{auto n=--refs;if(!n)delete this;return n;}
  HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid,void** out) noexcept override{*out=nullptr;if(iid==IID_IUnknown||iid==IID_IDataObject)*out=static_cast<IDataObject*>(this);if(!*out)return E_NOINTERFACE;AddRef();return S_OK;}
  HRESULT STDMETHODCALLTYPE GetData(FORMATETC* format,STGMEDIUM* medium) noexcept override{
    if(!format||!medium)return E_INVALIDARG;*medium={};HRESULT hr=QueryGetData(format);if(FAILED(hr))return hr;
    if(format->cfFormat!=CF_HDROP){
      return CopyStgMedium(&shellFormats.at(format->cfFormat),medium);
    }
    // Match 7-Zip PanelDrag.cpp: hover exposes an existing temporary directory,
    // without opening/decompressing the archive. Upstream commits final names
    // from QueryContinueDrag on release. WinUI owns that source here, so physical
    // release gates delayed rendering while it tracks the pointer and cursor.
    if(frameworkDrag&&!(GetAsyncKeyState(VK_LBUTTON)&0x8000))dropCommitted=true;
    traceDrag(L"GetData.committed",dropCommitted);
    if(!dropCommitted)return makeDropFiles({tempPath},medium);
    hr=prepare();if(FAILED(hr))return hr;return makeDropFiles(rootPaths,medium);
  }
  HRESULT STDMETHODCALLTYPE GetDataHere(FORMATETC*,STGMEDIUM*) noexcept override{return DATA_E_FORMATETC;}
  HRESULT STDMETHODCALLTYPE QueryGetData(FORMATETC* format) noexcept override{
    if(!format)return E_INVALIDARG;if(format->dwAspect!=DVASPECT_CONTENT)return DV_E_DVASPECT;
    if(format->cfFormat==CF_HDROP)return (format->tymed&TYMED_HGLOBAL)?S_OK:DV_E_TYMED;
    auto item=shellFormats.find(format->cfFormat);if(item==shellFormats.end())return DV_E_FORMATETC;
    return (format->tymed&item->second.tymed)?S_OK:DV_E_TYMED;
  }
  HRESULT STDMETHODCALLTYPE GetCanonicalFormatEtc(FORMATETC*,FORMATETC* output) noexcept override{if(!output)return E_INVALIDARG;output->ptd=nullptr;return DATA_S_SAMEFORMATETC;}
  HRESULT STDMETHODCALLTYPE SetData(FORMATETC* format,STGMEDIUM* medium,BOOL release) noexcept override{
    if(!format||!medium)return E_INVALIDARG;
    if(format->cfFormat==CF_HDROP)return DV_E_FORMATETC;
    if(format->dwAspect!=DVASPECT_CONTENT)return DV_E_DVASPECT;
    if(!(format->tymed&medium->tymed)||!medium->hGlobal)return DV_E_TYMED;
    STGMEDIUM stored=*medium;
    if(!release){stored={};HRESULT hr=CopyStgMedium(medium,&stored);if(FAILED(hr))return hr;}
    try{auto item=shellFormats.try_emplace(format->cfFormat,STGMEDIUM{}).first;ReleaseStgMedium(&item->second);item->second=stored;return S_OK;}
    catch(...){if(!release)ReleaseStgMedium(&stored);return E_OUTOFMEMORY;}
  }
  HRESULT STDMETHODCALLTYPE EnumFormatEtc(DWORD direction,IEnumFORMATETC** out) noexcept override;
  HRESULT STDMETHODCALLTYPE DAdvise(FORMATETC*,DWORD,IAdviseSink*,DWORD*) noexcept override{return OLE_E_ADVISENOTSUPPORTED;}
  HRESULT STDMETHODCALLTYPE DUnadvise(DWORD) noexcept override{return OLE_E_ADVISENOTSUPPORTED;}
  HRESULT STDMETHODCALLTYPE EnumDAdvise(IEnumSTATDATA** out) noexcept override{if(out)*out=nullptr;return OLE_E_ADVISENOTSUPPORTED;}
  HRESULT result()const{return preparationResult;}
  void commitDrop(){dropCommitted=true;}
  bool wasTransferred(DWORD effect)const{
    if(effect&(DROPEFFECT_COPY|DROPEFFECT_MOVE))return true;
    // Explorer can report an optimized move through SetData and return effect 0.
    for(auto name:{CFSTR_PERFORMEDDROPEFFECT,CFSTR_LOGICALPERFORMEDDROPEFFECT}){
      auto item=shellFormats.find(static_cast<CLIPFORMAT>(RegisterClipboardFormatW(name)));
      if(item==shellFormats.end()||item->second.tymed!=TYMED_HGLOBAL||GlobalSize(item->second.hGlobal)<sizeof(DWORD))continue;
      auto value=static_cast<const DWORD*>(GlobalLock(item->second.hGlobal));if(!value)continue;
      bool transferred=(*value&(DROPEFFECT_COPY|DROPEFFECT_MOVE))!=0;GlobalUnlock(item->second.hGlobal);if(transferred)return true;
    }
    return false;
  }
};
class DragFormatEnumerator final:public IEnumFORMATETC {
  std::atomic<ULONG> refs{1};UINT position=0;FORMATETC format{CF_HDROP,nullptr,DVASPECT_CONTENT,-1,TYMED_HGLOBAL};
public:
  ULONG STDMETHODCALLTYPE AddRef() noexcept override{return ++refs;}
  ULONG STDMETHODCALLTYPE Release() noexcept override{auto n=--refs;if(!n)delete this;return n;}
  HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid,void** out) noexcept override{*out=nullptr;if(iid==IID_IUnknown||iid==IID_IEnumFORMATETC)*out=static_cast<IEnumFORMATETC*>(this);if(!*out)return E_NOINTERFACE;AddRef();return S_OK;}
  HRESULT STDMETHODCALLTYPE Next(ULONG count,FORMATETC* out,ULONG* fetched) noexcept override{if(fetched)*fetched=0;if(count&& !out)return E_POINTER;ULONG copied=0;while(copied<count&&position==0){out[copied++]=format;position=1;}if(fetched)*fetched=copied;return copied==count?S_OK:S_FALSE;}
  HRESULT STDMETHODCALLTYPE Skip(ULONG count) noexcept override{if(position==0&&count){position=1;return count==1?S_OK:S_FALSE;}return count==0?S_OK:S_FALSE;}
  HRESULT STDMETHODCALLTYPE Reset() noexcept override{position=0;return S_OK;}
  HRESULT STDMETHODCALLTYPE Clone(IEnumFORMATETC** out) noexcept override{if(!out)return E_POINTER;auto clone=new(std::nothrow) DragFormatEnumerator();if(!clone)return E_OUTOFMEMORY;clone->position=position;*out=clone;return S_OK;}
};
HRESULT DragDataObject::EnumFormatEtc(DWORD direction,IEnumFORMATETC** out) noexcept{if(!out)return E_POINTER;*out=nullptr;if(direction!=DATADIR_GET)return E_NOTIMPL;auto enumerator=new(std::nothrow) DragFormatEnumerator();if(!enumerator)return E_OUTOFMEMORY;*out=enumerator;return S_OK;}
static HRESULT fillNewItemProperty(const wchar_t* path,const wchar_t* name,PROPID prop,PROPVARIANT* value){
  PropVariantInit(value);WIN32_FILE_ATTRIBUTE_DATA info;
  if(!GetFileAttributesExW(path,GetFileExInfoStandard,&info))return HRESULT_FROM_WIN32(GetLastError());
  switch(prop){case kpidPath:value->vt=VT_BSTR;value->bstrVal=SysAllocString(name);break;case kpidIsDir:value->vt=VT_BOOL;value->boolVal=(info.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY)?VARIANT_TRUE:VARIANT_FALSE;break;case kpidSize:value->vt=VT_UI8;value->uhVal.QuadPart=(UInt64(info.nFileSizeHigh)<<32)|info.nFileSizeLow;break;case kpidAttrib:value->vt=VT_UI4;value->ulVal=info.dwFileAttributes;break;case kpidMTime:value->vt=VT_FILETIME;value->filetime=info.ftLastWriteTime;break;}
  return S_OK;
}
class UpdateCallback final:public IArchiveUpdateCallback,public ICryptoGetTextPassword2 {
  Status& status;const wchar_t* const* paths;const wchar_t* const* names;
public:
  HRESULT result=S_OK;
  UpdateCallback(Status& s,const wchar_t* const* p,const wchar_t* const* n):status(s),paths(p),names(n){}
  REFS
  METHOD(QueryInterface,(REFIID iid,void** out)){*out=nullptr;if(iid==IID_IUnknown||iid==IID_IArchiveUpdateCallback||iid==IID_IProgress)*out=static_cast<IArchiveUpdateCallback*>(this);else if(iid==IID_ICryptoGetTextPassword2)*out=static_cast<ICryptoGetTextPassword2*>(this);if(!*out)return E_NOINTERFACE;AddRef();return S_OK;}
  METHOD(SetTotal,(UInt64 value)){status.total=value;return status.report(0);}
  METHOD(SetCompleted,(const UInt64* value)){return status.report(value?*value:0);}
  METHOD(GetUpdateItemInfo,(UInt32,Int32* data,Int32* props,UInt32* index)){*data=1;*props=1;*index=UInt32(-1);return status.report(0);}
  METHOD(GetProperty,(UInt32 i,PROPID prop,PROPVARIANT* value)){return fillNewItemProperty(paths[i],names[i],prop,value);}
  METHOD(GetStream,(UInt32 i,ISequentialInStream** stream)){*stream=nullptr;if(FAILED(status.report(0)))return E_ABORT;if(GetFileAttributesW(paths[i])&FILE_ATTRIBUTE_DIRECTORY)return S_OK;auto input=new Input(paths[i]);if(!input->valid()){input->Release();return HRESULT_FROM_WIN32(GetLastError());}*stream=input;return S_OK;}
  METHOD(SetOperationResult,(Int32 r)){if(r!=0)result=E_FAIL;return result;}
  METHOD(CryptoGetTextPassword2,(Int32* defined,BSTR* pw)){*defined=status.password.empty()?0:1;*pw=*defined?SysAllocString(status.password.c_str()):nullptr;return S_OK;}
};
// Rewrites the archive as a new file, copying every entry except the removed indices and
// appending new sources. The caller replaces the original only after this succeeds.
struct UpdateItem{int isNew;UInt32 indexInArchive;const wchar_t* path;const wchar_t* name;};
class RewriteCallback final:public IArchiveUpdateCallback,public ICryptoGetTextPassword2 {
  Status& status;const UpdateItem* items;UInt32 count;
public:
  HRESULT result=S_OK;
  RewriteCallback(Status& s,const UpdateItem* i,UInt32 c):status(s),items(i),count(c){}
  REFS
  METHOD(QueryInterface,(REFIID iid,void** out)){*out=nullptr;if(iid==IID_IUnknown||iid==IID_IArchiveUpdateCallback||iid==IID_IProgress)*out=static_cast<IArchiveUpdateCallback*>(this);else if(iid==IID_ICryptoGetTextPassword2)*out=static_cast<ICryptoGetTextPassword2*>(this);if(!*out)return E_NOINTERFACE;AddRef();return S_OK;}
  METHOD(SetTotal,(UInt64 value)){status.total=value;return status.report(0);}
  METHOD(SetCompleted,(const UInt64* value)){return status.report(value?*value:0);}
  METHOD(GetUpdateItemInfo,(UInt32 i,Int32* data,Int32* props,UInt32* index)){if(i>=count)return E_INVALIDARG;const auto& item=items[i];if(item.isNew){*data=1;*props=1;*index=UInt32(-1);}else{*data=0;*props=0;*index=item.indexInArchive;}return status.report(0);}
  METHOD(GetProperty,(UInt32 i,PROPID prop,PROPVARIANT* value)){if(i>=count||!items[i].isNew){PropVariantInit(value);return S_OK;}return fillNewItemProperty(items[i].path,items[i].name,prop,value);}
  METHOD(GetStream,(UInt32 i,ISequentialInStream** stream)){*stream=nullptr;if(i>=count)return E_INVALIDARG;if(!items[i].isNew)return S_OK;if(FAILED(status.report(0)))return E_ABORT;const wchar_t* path=items[i].path;if(GetFileAttributesW(path)&FILE_ATTRIBUTE_DIRECTORY)return S_OK;auto input=new Input(path);if(!input->valid()){input->Release();return HRESULT_FROM_WIN32(GetLastError());}*stream=input;return S_OK;}
  METHOD(SetOperationResult,(Int32 r)){if(r!=0)result=E_FAIL;return result;}
  METHOD(CryptoGetTextPassword2,(Int32* defined,BSTR* pw)){*defined=status.password.empty()?0:1;*pw=*defined?SysAllocString(status.password.c_str()):nullptr;return S_OK;}
};
API int __cdecl NzInitialize(const wchar_t* path){std::lock_guard<std::mutex> lock(initMutex);if(engine)return S_OK;engine=LoadLibraryExW(path,nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);if(!engine)return HRESULT_FROM_WIN32(GetLastError());createObject=reinterpret_cast<Creator>(GetProcAddress(engine,"CreateObject"));getHandlerProp=reinterpret_cast<HandlerProp>(GetProcAddress(engine,"GetHandlerProperty2"));return createObject&&getHandlerProp?S_OK:E_FAIL;}
API void __cdecl NzFree(void* ptr){CoTaskMemFree(ptr);}
API HRESULT __cdecl NzPickFolders(HWND owner,const wchar_t* title,wchar_t** output,int* length) noexcept{
  *output=nullptr;
  *length=0;
  try{
    Ptr<IFileOpenDialog> dialog;
    HRESULT hr=CoCreateInstance(__uuidof(FileOpenDialog),nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(dialog.out()));
    if(FAILED(hr))return hr;
    FILEOPENDIALOGOPTIONS options{};
    if(FAILED(hr=dialog->GetOptions(&options)))return hr;
    if(FAILED(hr=dialog->SetOptions(options|FOS_PICKFOLDERS|FOS_ALLOWMULTISELECT|FOS_FORCEFILESYSTEM)))return hr;
    if(FAILED(hr=dialog->SetTitle(title)))return hr;
    if(FAILED(hr=dialog->Show(owner)))return hr;

    Ptr<IShellItemArray> items;
    if(FAILED(hr=dialog->GetResults(items.out())))return hr;
    DWORD count=0;
    if(FAILED(hr=items->GetCount(&count)))return hr;
    std::wstring paths;
    for(DWORD i=0;i<count;++i){
      Ptr<IShellItem> item;
      if(FAILED(hr=items->GetItemAt(i,item.out())))return hr;
      PWSTR name=nullptr;
      hr=item->GetDisplayName(SIGDN_FILESYSPATH,&name);
      std::unique_ptr<wchar_t,decltype(&CoTaskMemFree)> path(name,CoTaskMemFree);
      if(FAILED(hr))return hr;
      paths.append(path.get());
      paths.push_back(L'\0');
    }
    if(paths.empty())return S_OK;
    if(paths.size()>INT_MAX)return E_OUTOFMEMORY;
    const auto bytes=paths.size()*sizeof(wchar_t);
    auto buffer=static_cast<wchar_t*>(CoTaskMemAlloc(bytes));
    if(!buffer)return E_OUTOFMEMORY;
    memcpy(buffer,paths.data(),bytes);
    *output=buffer;
    *length=static_cast<int>(paths.size());
    return S_OK;
  }catch(...){return E_OUTOFMEMORY;}
}
API void __cdecl NzGetDragDiagnostics(wchar_t** output){*output=nullptr;size_t bytes=(dragDiagnostics.size()+1)*sizeof(wchar_t);*output=static_cast<wchar_t*>(CoTaskMemAlloc(bytes));if(*output)memcpy(*output,dragDiagnostics.c_str(),bytes);}
API int __cdecl NzCreateArchiveDragData(IUnknown* package,HWND owner,const wchar_t* archive,const wchar_t* password,const UInt32* indices,const wchar_t* const* outputPaths,UInt32 count,const wchar_t* const* roots,UInt32 rootCount,const wchar_t* temp,const wchar_t* preparationTitle,DragDataObject** session){
  if(!session)return E_POINTER;*session=nullptr;
  if(!package||!archive||!indices||!outputPaths||!count||count>1000000||!roots||!rootCount||rootCount>1000000||!temp)return E_INVALIDARG;
  dragDiagnostics.clear();
  try{
    Ptr<IDataObjectProvider> provider;HRESULT hr=package->QueryInterface(IID_PPV_ARGS(provider.out()));if(FAILED(hr))return hr;
    Ptr<DragDataObject> data;data.p=new DragDataObject(archive,password,temp,indices,outputPaths,count,roots,rootCount,nullptr,nullptr,owner,preparationTitle,true);
    hr=provider->SetDataObject(data.p);if(FAILED(hr))return hr;
    *session=data.p;data.p=nullptr;return S_OK;
  }catch(...){return E_OUTOFMEMORY;}
}
API int __cdecl NzArchiveDragResult(DragDataObject* session){return session?session->result():E_POINTER;}
API int __cdecl NzCreateArchiveDragDataIsolated(IUnknown* package,HWND owner,const wchar_t* archive,const wchar_t* password,const UInt32* indices,const wchar_t* const* outputPaths,UInt32 count,const wchar_t* const* roots,UInt32 rootCount,const wchar_t* temp,const wchar_t* title,int(__cdecl* prepare)(void*,Progress,void*),void* state,void(__cdecl* release)(void*),DragDataObject** session){
  if(!prepare)return E_INVALIDARG;
  HRESULT hr=NzCreateArchiveDragData(package,owner,archive,password,indices,outputPaths,count,roots,rootCount,temp,title,session);
  if(SUCCEEDED(hr))(*session)->setIsolatedPrepare(prepare,state,release);
  return hr;
}
API int __cdecl NzArchiveDragWasTransferred(DragDataObject* session){return session&&session->wasTransferred(DROPEFFECT_NONE)?1:0;}
API void __cdecl NzReleaseArchiveDragData(DragDataObject* session){if(session)session->Release();}

namespace {
namespace RarHeader = NArchive::NRar::NHeader;

class RarCommentInput final : public ISequentialInStream {
  const std::vector<Byte>& bytes;
  size_t position=0;
public:
  explicit RarCommentInput(const std::vector<Byte>& data):bytes(data){}
  REFS
  METHOD(QueryInterface,(REFIID iid,void** out)){
    *out=nullptr;
    if(iid!=IID_IUnknown&&iid!=IID_ISequentialInStream)return E_NOINTERFACE;
    *out=static_cast<ISequentialInStream*>(this);
    AddRef();
    return S_OK;
  }
  METHOD(Read,(void* data,UInt32 size,UInt32* processed)){
    const auto count=static_cast<UInt32>(std::min<size_t>(size,bytes.size()-position));
    if(count)memcpy(data,bytes.data()+position,count);
    position+=count;
    if(processed)*processed=count;
    return S_OK;
  }
};

class RarCommentProgress final : public ICompressProgressInfo {
  Status& status;
  UInt64 position;
public:
  RarCommentProgress(Status& status,UInt64 position):status(status),position(position){}
  REFS
  METHOD(QueryInterface,(REFIID iid,void** out)){
    *out=nullptr;
    if(iid!=IID_IUnknown&&iid!=IID_ICompressProgressInfo)return E_NOINTERFACE;
    *out=static_cast<ICompressProgressInfo*>(this);
    AddRef();
    return S_OK;
  }
  METHOD(SetRatioInfo,(const UInt64*,const UInt64*)){
    return status.report(position);
  }
};

bool readRarBytes(IInStream* stream,UInt64 offset,void* data,UInt32 size){
  UInt32 read=0;
  return stream->Seek(offset,FILE_BEGIN,nullptr)==S_OK&&
    stream->Read(data,size,&read)==S_OK&&read==size;
}

UInt32 getRarCrc(IHasher* crc,const Byte* bytes,UInt32 size){
  Byte digest[4];
  crc->Init();
  crc->Update(bytes,size);
  crc->Final(digest);
  return GetUi32(digest);
}

HRESULT decodeRarComment(Byte method,Byte version,std::vector<Byte>& bytes,UInt64 unpackedSize,Status& status,UInt64 position){
  if(method=='0')return bytes.size()==unpackedSize?S_OK:S_FALSE;
  if(method<'1'||method>'5'||version>40)return S_FALSE;

  // Use the same RAR decoder IDs as the 7-Zip RAR handler.
  const Byte decoder=version<20?1:version<29?2:3;
  const GUID id={k_7zip_GUID_Data1,k_7zip_GUID_Data2,k_7zip_GUID_Data3_Decoder,{decoder,3,4,0,0,0,0,0}};
  Ptr<ICompressCoder> coder;
  Ptr<ICompressSetDecoderProperties2> properties;
  if(createObject(&id,&IID_ICompressCoder,reinterpret_cast<void**>(coder.out()))!=S_OK||
    coder->QueryInterface(IID_ICompressSetDecoderProperties2,reinterpret_cast<void**>(properties.out()))!=S_OK)return S_FALSE;
  const Byte solid=0;
  if(properties->SetDecoderProperties2(&solid,1)!=S_OK)return S_FALSE;

  Ptr<ISequentialInStream> input;input.p=new RarCommentInput(bytes);
  Ptr<Output> output;output.p=new Output(nullptr,unpackedSize);
  // The RAR3 decoder calls SetRatioInfo even when the caller has no progress UI.
  Ptr<RarCommentProgress> progress;progress.p=new RarCommentProgress(status,position);
  const UInt64 packedSize=bytes.size();
  const HRESULT decoded=coder->Code(input.p,output.p,&packedSize,&unpackedSize,progress.p);
  if(decoded!=S_OK)return decoded;
  if(output->written!=unpackedSize)return S_FALSE;
  bytes.swap(output->bytes);
  return S_OK;
}

HRESULT readRar4Comment(Archive& archive,std::wstring& text){
  constexpr UInt64 maxCommentSize=256*1024;
  constexpr Byte marker[]={0x52,0x61,0x72,0x21,0x1a,0x07,0};
  constexpr UInt32 blockPrefixSize=7;
  constexpr UInt32 fileHeaderSize=32;
  Variant offset;
  archive.archive->GetArchiveProperty(kpidOffset,&offset.v);
  const UInt64 start=offset.v.vt==VT_UI8?offset.v.uhVal.QuadPart:0;
  UInt64 end=0;
  auto stream=archive.input.p;
  Byte main[sizeof(marker)+RarHeader::NArchive::kArchiveHeaderSize];
  if(stream->Seek(0,FILE_END,&end)!=S_OK||start>end||end-start<sizeof(main)||
    !readRarBytes(stream,start,main,sizeof(main))||memcmp(main,marker,sizeof(marker))!=0)return S_OK;
  const Byte* mainHeader=main+sizeof(marker);
  const UInt32 mainSize=GetUi16(mainHeader+5);
  if(mainHeader[2]!=RarHeader::NBlockType::kArchiveHeader||mainSize<RarHeader::NArchive::kArchiveHeaderSize||
    (GetUi16(mainHeader+3)&RarHeader::NArchive::kBlockEncryption))return S_OK;

  UInt64 position=start+sizeof(marker);
  if(mainSize>end-position)return S_OK;
  position+=mainSize;

  // The RAR handler skips service blocks. Walk their headers without extracting entries.
  while(end-position>=blockPrefixSize){
    if(FAILED(archive.status.report(position)))return E_ABORT;
    Byte block[fileHeaderSize+8+3];
    const auto prefix=static_cast<UInt32>(std::min<UInt64>(sizeof(block),end-position));
    if(!readRarBytes(stream,position,block,prefix))break;
    const Byte type=block[2];
    const UInt32 flags=GetUi16(block+3);
    const UInt32 headerSize=GetUi16(block+5);
    if(headerSize<blockPrefixSize||headerSize>end-position||type==RarHeader::NBlockType::kEndOfArchive)break;

    const bool service=type==RarHeader::NBlockType::kSubBlock;
    const bool fileHeader=service||type==RarHeader::NBlockType::kFileHeader;
    const bool large=fileHeader&&(flags&RarHeader::NFile::kSize64Bits);
    const UInt32 nameOffset=fileHeaderSize+(large?8:0);
    UInt64 packed=0;
    if(fileHeader||(flags&RarHeader::NBlock::kLongBlock)){
      if(headerSize<(fileHeader?nameOffset:11))break;
      packed=GetUi32(block+7);
      if(large)packed|=UInt64(GetUi32(block+32))<<32;
    }
    const UInt64 dataPosition=position+headerSize;
    if(packed>end-dataPosition)break;

    if(service&&headerSize>=nameOffset+3&&GetUi16(block+26)==3&&memcmp(block+nameOffset,"CMT",3)==0){
      constexpr UInt32 unsupportedFlags=RarHeader::NFile::kSplitBefore|RarHeader::NFile::kSplitAfter|
        RarHeader::NFile::kEncrypted|RarHeader::NFile::kComment|RarHeader::NFile::kSolid;
      UInt64 unpacked=GetUi32(block+11);
      if(large)unpacked|=UInt64(GetUi32(block+36))<<32;
      if((flags&unsupportedFlags)||!packed||!unpacked||packed>maxCommentSize||unpacked>maxCommentSize)break;

      const GUID id={k_7zip_GUID_Data1,k_7zip_GUID_Data2,k_7zip_GUID_Data3_Hasher,{1,0,0,0,0,0,0,0}};
      Ptr<IHasher> crc;
      if(createObject(&id,&IID_IHasher,reinterpret_cast<void**>(crc.out()))!=S_OK||crc->GetDigestSize()!=4)break;
      std::vector<Byte> header(headerSize);
      if(!readRarBytes(stream,position,header.data(),headerSize)||
        (getRarCrc(crc.p,header.data()+2,headerSize-2)&0xffff)!=GetUi16(block))break;

      std::vector<Byte> bytes(static_cast<size_t>(packed));
      if(!readRarBytes(stream,dataPosition,bytes.data(),static_cast<UInt32>(packed)))break;
      const HRESULT decoded=decodeRarComment(block[25],block[24],bytes,unpacked,archive.status,dataPosition);
      if(decoded==E_ABORT)return decoded;
      if(decoded!=S_OK||getRarCrc(crc.p,bytes.data(),static_cast<UInt32>(unpacked))!=GetUi32(block+16))break;

      // The CMT subheader's attribute field identifies UTF-16LE; plain comments use ANSI.
      if(GetUi32(block+28)&1){
        if(bytes.size()%2!=0)break;
        text.resize(bytes.size()/2);
        for(size_t i=0;i<text.size();++i)text[i]=GetUi16(bytes.data()+i*2);
      }else{
        const auto length=static_cast<int>(bytes.size());
        const auto data=reinterpret_cast<const char*>(bytes.data());
        const int count=MultiByteToWideChar(CP_ACP,0,data,length,nullptr,0);
        if(count>0){
          text.resize(count);
          if(!MultiByteToWideChar(CP_ACP,0,data,length,text.data(),count))text.clear();
        }
      }
      break;
    }
    position=dataPosition+packed;
  }
  return S_OK;
}
}

API int __cdecl NzComment(const wchar_t* path,const wchar_t* password,wchar_t** comment,Progress progress,void* ctx){
  if(!comment)return E_POINTER;*comment=nullptr;
  try{
    Archive a(password,progress,ctx);HRESULT hr=a.open(path);if(FAILED(hr))return hr;
    Variant prop;hr=a.archive->GetArchiveProperty(kpidComment,&prop.v);if(FAILED(hr))return hr;
    std::wstring text;
    if(prop.v.vt==VT_BSTR&&prop.v.bstrVal)text=prop.v.bstrVal;
    if(text.empty()&&a.isRar4){hr=readRar4Comment(a,text);if(FAILED(hr))return hr;}
    const auto n=(text.size()+1)*sizeof(wchar_t);
    *comment=static_cast<wchar_t*>(CoTaskMemAlloc(n));if(!*comment)return E_OUTOFMEMORY;
    memcpy(*comment,text.c_str(),n);return S_OK;
  }catch(...){return E_OUTOFMEMORY;}
}
constexpr UInt32 MetadataCreated=8,MetadataAccessed=16,MetadataAttributes=32,MetadataComment=128,MetadataCrc=256,MetadataMethod=512,MetadataCharacteristics=1024,MetadataHostOS=2048,MetadataVersion=4096,MetadataVolume=8192,MetadataOffset=16384,MetadataFolders=32768,MetadataFiles=65536;
API int __cdecl NzIsTar(const wchar_t* path,Progress progress,void* ctx){
  try{
    Archive archive(nullptr,progress,ctx);
    const HRESULT hr=archive.open(path,true);
    return hr==DataInvalid?S_FALSE:hr;
  }catch(...){return E_OUTOFMEMORY;}
}
API int __cdecl NzList(const wchar_t* path,const wchar_t* password,UInt32 metadataMask,wchar_t** json,Progress progress,void* ctx){
  *json=nullptr;
  try{
    Archive a(password,progress,ctx);HRESULT hr=a.open(path);if(FAILED(hr))return hr;
    UInt32 count=0;if(FAILED(hr=a.archive->GetNumberOfItems(&count)))return hr;if(count>1000000)return SizeLimit;
    std::wstring text=L"[";
    for(UInt32 i=0;i<count;i++){
      if(FAILED(a.status.report(i)))return E_ABORT;
      std::wstring name;if(FAILED(hr=a.itemPath(i,name)))return hr;
      Variant size,packed,dir,encrypted,modified,created,accessed,attrs,comment,crc,method,characteristics,host,version,volume,offset,folders,files;
      a.archive->GetProperty(i,kpidSize,&size.v);a.archive->GetProperty(i,kpidPackSize,&packed.v);
      a.archive->GetProperty(i,kpidIsDir,&dir.v);a.archive->GetProperty(i,kpidEncrypted,&encrypted.v);a.archive->GetProperty(i,kpidMTime,&modified.v);
      if(a.usesDotRoot&&propBool(dir.v)&&(name.empty()||name==L"."))continue;
      if(metadataMask&MetadataCreated)a.archive->GetProperty(i,kpidCTime,&created.v);
      if(metadataMask&MetadataAccessed)a.archive->GetProperty(i,kpidATime,&accessed.v);
      if(metadataMask&MetadataAttributes)a.archive->GetProperty(i,kpidAttrib,&attrs.v);
      if(metadataMask&MetadataComment)a.archive->GetProperty(i,kpidComment,&comment.v);
      if(metadataMask&MetadataCrc)a.archive->GetProperty(i,kpidCRC,&crc.v);
      if(metadataMask&MetadataMethod)a.archive->GetProperty(i,kpidMethod,&method.v);
      if(metadataMask&MetadataCharacteristics)a.archive->GetProperty(i,kpidCharacts,&characteristics.v);
      if(metadataMask&MetadataHostOS)a.archive->GetProperty(i,kpidHostOS,&host.v);
      if(metadataMask&MetadataVersion)a.archive->GetProperty(i,kpidUnpackVer,&version.v);
      if(metadataMask&MetadataVolume)a.archive->GetProperty(i,kpidVolumeIndex,&volume.v);
      if(metadataMask&MetadataOffset)a.archive->GetProperty(i,kpidOffset,&offset.v);
      if(metadataMask&MetadataFolders)a.archive->GetProperty(i,kpidNumSubDirs,&folders.v);
      if(metadataMask&MetadataFiles)a.archive->GetProperty(i,kpidNumSubFiles,&files.v);
      if(text.size()>1)text+=L",";
      auto ft=[](const PROPVARIANT& v)->UInt64{return v.vt==VT_FILETIME?(UInt64(v.filetime.dwHighDateTime)<<32)|v.filetime.dwLowDateTime:0;};
      text+=L"{\"Index\":"+std::to_wstring(i)+L",\"Path\":"+quote(name)+
        L",\"Size\":"+std::to_wstring(number(size.v))+L",\"PackedSize\":"+(packed.v.vt==VT_EMPTY?L"null":std::to_wstring(number(packed.v)))+
        L",\"IsDirectory\":"+(propBool(dir.v)?L"true":L"false")+L",\"Encrypted\":"+(propBool(encrypted.v)?L"true":L"false")+
        L",\"IsLink\":"+(archiveLink(a.archive.p,i)?L"true":L"false")+L",\"FileTime\":"+std::to_wstring(ft(modified.v))+
        L",\"CreatedFileTime\":"+std::to_wstring(ft(created.v))+L",\"AccessedFileTime\":"+std::to_wstring(ft(accessed.v))+
        L",\"Attributes\":"+jsonText(attrs.v)+L",\"ItemComment\":"+jsonText(comment.v)+L",\"Crc\":"+jsonText(crc.v)+
        L",\"Method\":"+jsonText(method.v)+L",\"Characteristics\":"+jsonText(characteristics.v)+L",\"HostOS\":"+jsonText(host.v)+
        L",\"Version\":"+jsonText(version.v)+L",\"VolumeIndex\":"+jsonText(volume.v)+L",\"Offset\":"+jsonText(offset.v)+
        L",\"FolderCount\":"+jsonText(folders.v)+L",\"FileCount\":"+jsonText(files.v)+L"}";
    }
    text+=L"]";const auto n=(text.size()+1)*sizeof(wchar_t);*json=static_cast<wchar_t*>(CoTaskMemAlloc(n));if(!*json)return E_OUTOFMEMORY;
    memcpy(*json,text.c_str(),n);return S_OK;
  }catch(...){return E_OUTOFMEMORY;}
}
static bool matchesArchiveName(const Archive& archive,UInt32 index,const wchar_t* expected){
  if(!expected)return true;
  std::wstring actual,wanted=expected;
  if(FAILED(archive.itemPath(index,actual)))return false;
  std::replace(actual.begin(),actual.end(),L'\\',L'/');std::replace(wanted.begin(),wanted.end(),L'\\',L'/');
  while(!actual.empty()&&actual.back()==L'/')actual.pop_back();
  while(!wanted.empty()&&wanted.back()==L'/')wanted.pop_back();
  return actual==wanted;
}
static int testEntry(const wchar_t* path,const wchar_t* password,UInt32 index,Progress progress,void* ctx,const wchar_t* expected){
  try{
    Archive a(password,progress,ctx);HRESULT hr=a.open(path);if(FAILED(hr))return hr;
    if(!matchesArchiveName(a,index,expected))return HRESULT(0x80040205);
    if(archiveLink(a.archive.p,index))return E_INVALIDARG;
    Ptr<Output> stream;stream.p=new Output(nullptr,UINT64_MAX,true);
    Ptr<ExtractCallback> callback;callback.p=new ExtractCallback(a.status,stream.p);
    hr=a.archive->Extract(&index,1,0,callback.p);
    if(FAILED(hr))return a.status.passwordAsked&&hr!=E_ABORT?PasswordRequired:hr;
    return callback->result;
  }catch(...){return E_OUTOFMEMORY;}
}
static int extractOne(const wchar_t* path,const wchar_t* password,UInt32 index,const wchar_t* output,UInt64 limit,unsigned char** data,UInt64* size,Progress progress,void* ctx,const wchar_t* expected){if(data)*data=nullptr;if(size)*size=0;try{Archive a(password,progress,ctx);HRESULT hr=a.open(path);if(FAILED(hr))return hr;if(!matchesArchiveName(a,index,expected))return HRESULT(0x80040205);if(archiveLink(a.archive.p,index))return E_INVALIDARG;Variant property;a.archive->GetProperty(index,kpidSize,&property.v);if(number(property.v)>limit)return SizeLimit;Ptr<Output> stream;stream.p=new Output(output,limit);if(!stream->valid())return HRESULT_FROM_WIN32(GetLastError());Ptr<ExtractCallback> callback;callback.p=new ExtractCallback(a.status,stream.p);hr=a.archive->Extract(&index,1,0,callback.p);if(FAILED(hr))return a.status.passwordAsked&&hr!=E_ABORT?PasswordRequired:hr;if(FAILED(callback->result))return callback->result;if(!output&&data&&size){*size=stream->bytes.size();*data=static_cast<unsigned char*>(CoTaskMemAlloc(size_t(*size?*size:1)));if(!*data)return E_OUTOFMEMORY;if(*size)memcpy(*data,stream->bytes.data(),size_t(*size));}return S_OK;}catch(...){return E_OUTOFMEMORY;}}
static int extractBatch(const wchar_t* path,const wchar_t* password,const UInt32* indices,const wchar_t* const* outputs,const UInt64* limits,UInt32 count,ExtractItem itemCallback,Progress progress,void* ctx,const wchar_t* const* expected,bool checkRecycleEligibility,UInt64 maxTotal){
  try{
    if(!count&&!checkRecycleEligibility)return S_OK;
    if((count&&(!indices||!outputs||!limits))||!itemCallback||count>1000000)return E_INVALIDARG;
    Archive a(password,progress,ctx);HRESULT hr=a.open(path);if(FAILED(hr))return hr;
    UInt32 itemCount=0;if(FAILED(hr=a.archive->GetNumberOfItems(&itemCount)))return hr;
    std::unordered_map<UInt32,BatchItem> items;items.reserve(count);std::vector<UInt32> sorted;
    if(count)sorted.assign(indices,indices+count);
    for(UInt32 i=0;i<count;i++){
      if(FAILED(a.status.report(0)))return E_ABORT;
      if(indices[i]>=itemCount||!outputs[i]||!*outputs[i])return E_INVALIDARG;
      if(expected&&!matchesArchiveName(a,indices[i],expected[i]))return HRESULT(0x80040205);
      Variant size,dir,link,hard,attrs,time;
      if(FAILED(hr=a.archive->GetProperty(indices[i],kpidSize,&size.v)))return hr;
      a.archive->GetProperty(indices[i],kpidIsDir,&dir.v);a.archive->GetProperty(indices[i],kpidSymLink,&link.v);a.archive->GetProperty(indices[i],kpidHardLink,&hard.v);a.archive->GetProperty(indices[i],kpidAttrib,&attrs.v);
      a.archive->GetProperty(indices[i],kpidMTime,&time.v);
      if(propBool(dir.v)||archiveLink(a.archive.p,indices[i]))return E_INVALIDARG;
      if(number(size.v)>limits[i])return SizeLimit;
      // Some stream handlers cannot supply kpidSize until extraction.
      const UInt64 limit=(size.v.vt==VT_EMPTY)?limits[i]:std::min(limits[i],std::max<UInt64>(number(size.v),1));
      UInt64 modifiedTime=time.v.vt==VT_FILETIME?(UInt64(time.v.filetime.dwHighDateTime)<<32)|time.v.filetime.dwLowDateTime:0;
      if(!items.emplace(indices[i],BatchItem{outputs[i],limit,modifiedTime}).second)return E_INVALIDARG;
    }
    UInt32 recyclableItemCount=UInt32(-1);
    if(checkRecycleEligibility){
      Variant volume,volumeCount,errors;
      a.archive->GetArchiveProperty(kpidIsVolume,&volume.v);
      a.archive->GetArchiveProperty(kpidNumVolumes,&volumeCount.v);
      a.archive->GetArchiveProperty(kpidErrorFlags,&errors.v);
      // Keep volume sets together and retain archives with decoder-reported damage.
      const std::wstring source(path);
      const bool split=(source.size()>4&&source.compare(source.size()-4,4,L".001")==0)||
        propBool(volume.v)||number(volumeCount.v)>1;
      if(!split&&number(errors.v)==0)recyclableItemCount=itemCount;
    }
    if(expected||checkRecycleEligibility){a.status.total=0;if(FAILED(hr=itemCallback(recyclableItemCount,2,ctx)))return hr;}
    if(!count)return S_OK;
    // The SDK requires ascending indices. One Extract call preserves solid decoder
    // state and avoids reopening/parsing the archive for every output file.
    std::sort(sorted.begin(),sorted.end());
    Ptr<BatchExtractCallback> callback;callback.p=new BatchExtractCallback(a.status,items,itemCallback,ctx,maxTotal);
    hr=a.archive->Extract(sorted.data(),count,0,callback.p);
    if(FAILED(hr))return a.status.passwordAsked&&hr!=E_ABORT?PasswordRequired:hr;
    return callback->result;
  }catch(...){return E_OUTOFMEMORY;}
}
API int __cdecl NzExtract(const wchar_t* path,const wchar_t* password,UInt32 index,const wchar_t* output,UInt64 limit,unsigned char** data,UInt64* size,Progress progress,void* ctx){return extractOne(path,password,index,output,limit,data,size,progress,ctx,nullptr);}
API int __cdecl NzExtractChecked(const wchar_t* path,const wchar_t* password,UInt32 index,const wchar_t* output,UInt64 limit,unsigned char** data,UInt64* size,Progress progress,void* ctx,const wchar_t* expected){return extractOne(path,password,index,output,limit,data,size,progress,ctx,expected);}
API int __cdecl NzTestEntry(const wchar_t* path,const wchar_t* password,UInt32 index,Progress progress,void* ctx,const wchar_t* expected){return testEntry(path,password,index,progress,ctx,expected);}
API int __cdecl NzExtractBatch(const wchar_t* path,const wchar_t* password,const UInt32* indices,const wchar_t* const* outputs,const UInt64* limits,UInt32 count,ExtractItem itemCallback,Progress progress,void* ctx){return extractBatch(path,password,indices,outputs,limits,count,itemCallback,progress,ctx,nullptr,false,UINT64_MAX);}
API int __cdecl NzExtractBatchChecked(const wchar_t* path,const wchar_t* password,const UInt32* indices,const wchar_t* const* outputs,const UInt64* limits,UInt32 count,ExtractItem itemCallback,Progress progress,void* ctx,const wchar_t* const* expected,UInt64 maxTotal){if(count&&!expected)return E_INVALIDARG;return extractBatch(path,password,indices,outputs,limits,count,itemCallback,progress,ctx,expected,false,maxTotal);}
API int __cdecl NzExtractBatchForRecycle(const wchar_t* path,const wchar_t* password,const UInt32* indices,const wchar_t* const* outputs,const UInt64* limits,UInt32 count,ExtractItem itemCallback,Progress progress,void* ctx,const wchar_t* const* expected,UInt64 maxTotal){if(count&&!expected)return E_INVALIDARG;return extractBatch(path,password,indices,outputs,limits,count,itemCallback,progress,ctx,expected,true,maxTotal);}
API int __cdecl NzTest(const wchar_t* path,const wchar_t* password,Progress progress,void* ctx){try{Archive a(password,progress,ctx);HRESULT hr=a.open(path);if(FAILED(hr))return hr;Ptr<ExtractCallback> callback;callback.p=new ExtractCallback(a.status,nullptr);hr=a.archive->Extract(nullptr,UInt32(-1),1,callback.p);return FAILED(hr)?hr:callback->result;}catch(...){return E_FAIL;}}
API int __cdecl NzCreate(const wchar_t* path,int format,int level,const wchar_t* method,const wchar_t* password,int encryptNames,const wchar_t* const* paths,const wchar_t* const* names,UInt32 count,Progress progress,void* ctx,UInt64 volumeSize){try{if(!createObject)return E_UNEXPECTED;if(volumeSize&&volumeSize<(1<<20))return E_INVALIDARG;if(format<0||format>2)return E_INVALIDARG;const BYTE handler=format==1?1:format==2?0xEE:7;GUID cls={0x23170F69,0x40C1,0x278A,{0x10,0,0,1,0x10,handler,0,0}};Ptr<IOutArchive> archive;HRESULT hr=createObject(&cls,&IID_IOutArchive,reinterpret_cast<void**>(archive.out()));if(FAILED(hr))return hr;Ptr<ISetProperties> props;if(SUCCEEDED(archive->QueryInterface(IID_ISetProperties,reinterpret_cast<void**>(props.out())))){const wchar_t* keys[4];PROPVARIANT values[4]{};UInt32 n=0;keys[n]=L"x";values[n].vt=VT_UI4;values[n].ulVal=level;n++;if(format==1&&volumeSize){keys[n]=L"cu";values[n].vt=VT_BOOL;values[n].boolVal=VARIANT_TRUE;n++;}if(format!=2&&method&&*method){keys[n]=format==1?L"m":L"0";if(format==1&&_wcsicmp(method,L"Copy")==0){values[n].vt=VT_UI4;values[n].ulVal=0;}else{values[n].vt=VT_BSTR;values[n].bstrVal=SysAllocString(method);}n++;}if(password&&*password){if(format==1){keys[n]=L"em";values[n].vt=VT_BSTR;values[n].bstrVal=SysAllocString(L"AES256");n++;}else if(format==0){keys[n]=L"he";values[n].vt=VT_BOOL;values[n].boolVal=encryptNames?VARIANT_TRUE:VARIANT_FALSE;n++;}}hr=props->SetProperties(keys,values,n);for(UInt32 i=0;i<n;i++)PropVariantClear(&values[i]);if(FAILED(hr))return hr;}Status status(password,progress,ctx);Ptr<IOutStream> output;if(volumeSize)output.p=new VolumeOutput(path,volumeSize);else{auto stream=new Output(path,UINT64_MAX);output.p=stream;if(!stream->valid())return HRESULT_FROM_WIN32(GetLastError());}Ptr<UpdateCallback> callback;callback.p=new UpdateCallback(status,paths,names);hr=archive->UpdateItems(output.p,count,callback.p);return FAILED(hr)?hr:callback->result;}catch(...){return E_FAIL;}}
API int __cdecl NzUpdate(const wchar_t* path,const wchar_t* output,const wchar_t* password,int zip,const UInt32* removeIndices,UInt32 removeCount,const wchar_t* const* addPaths,const wchar_t* const* addNames,UInt32 addCount,Progress progress,void* ctx){
  try{
    if(!createObject)return E_UNEXPECTED;
    Archive a(password,progress,ctx);
    HRESULT hr=a.open(path);
    if(FAILED(hr))return hr;
    Ptr<IOutArchive> out;
    if(FAILED(a.archive->QueryInterface(IID_IOutArchive,reinterpret_cast<void**>(out.out()))))return UpdateUnsupported;
    // Keep an encrypted 7z header encrypted when the opened archive required the password.
    if(!a.status.password.empty()&&a.status.passwordAsked){
      Ptr<ISetProperties> props;
      if(SUCCEEDED(out->QueryInterface(IID_ISetProperties,reinterpret_cast<void**>(props.out())))){
        const wchar_t* keys[]={L"he"};PROPVARIANT value{};value.vt=VT_BOOL;value.boolVal=VARIANT_TRUE;props->SetProperties(keys,&value,1);
      }
    }
    // ZIP defaults to ZipCrypto when only a password is given; keep AES-256 like archive creation.
    if(zip&&password&&*password){
      Ptr<ISetProperties> props;
      if(SUCCEEDED(out->QueryInterface(IID_ISetProperties,reinterpret_cast<void**>(props.out())))){
        const wchar_t* keys[]={L"em"};PROPVARIANT value{};value.vt=VT_BSTR;value.bstrVal=SysAllocString(L"AES256");
        if(value.bstrVal){props->SetProperties(keys,&value,1);PropVariantClear(&value);}
      }
    }
    UInt32 existing=0;
    if(FAILED(hr=a.archive->GetNumberOfItems(&existing)))return hr;
    if(existing>1000000||addCount>1000000)return SizeLimit;
    std::vector<char> removed(existing,0);
    for(UInt32 i=0;i<removeCount;i++){
      if(removeIndices[i]>=existing)return E_INVALIDARG;
      removed[removeIndices[i]]=1;
    }
    std::vector<UpdateItem> items;
    items.reserve(static_cast<size_t>(existing)+addCount);
    for(UInt32 i=0;i<existing;i++)if(!removed[i])items.push_back({0,i,nullptr,nullptr});
    for(UInt32 i=0;i<addCount;i++)items.push_back({1,UInt32(-1),addPaths[i],addNames[i]});
    Status status(password,progress,ctx);
    Ptr<Output> outputStream;
    outputStream.p=new Output(output,UINT64_MAX);
    if(!outputStream->valid())return HRESULT_FROM_WIN32(GetLastError());
    Ptr<RewriteCallback> callback;
    callback.p=new RewriteCallback(status,items.data(),static_cast<UInt32>(items.size()));
    hr=out->UpdateItems(outputStream.p,static_cast<UInt32>(items.size()),callback.p);
    return FAILED(hr)?hr:callback->result;
  }catch(...){return E_OUTOFMEMORY;}
}
