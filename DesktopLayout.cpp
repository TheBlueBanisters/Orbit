#include <windows.h>
#include <shlobj.h>
#include <exdisp.h>
#include <shlguid.h>
#include <vector>
#include <limits>
#include <algorithm>
#include <new>
#include <wrl/client.h>
#include <wrl/implements.h>
#include <commoncontrols.h>

using Microsoft::WRL::ComPtr;

static HHOOK drawerHook;
static HWND drawerOwner;
static LRESULT CALLBACK WatchDrawerClick(int code,WPARAM message,LPARAM data) {
    if(code==HC_ACTION && (message==WM_LBUTTONDOWN || message==WM_RBUTTONDOWN ||
        message==WM_MBUTTONDOWN || message==WM_XBUTTONDOWN)) {
        auto event=reinterpret_cast<const MSLLHOOKSTRUCT*>(data);
        if(WindowFromPoint(event->pt)!=drawerOwner) PostMessageW(drawerOwner,WM_APP+41,0,0);
    }
    return CallNextHookEx(nullptr,code,message,data);
}

extern "C" __declspec(dllexport) void WINAPI WatchDrawer(HWND owner) {
    if(drawerHook) {
        UnhookWindowsHookEx(drawerHook);
        drawerHook=nullptr;
    }
    drawerOwner=owner;
    if(owner) drawerHook=SetWindowsHookExW(WH_MOUSE_LL,WatchDrawerClick,nullptr,0);
}

class ShelfDragSource final : public Microsoft::WRL::RuntimeClass<
    Microsoft::WRL::RuntimeClassFlags<Microsoft::WRL::ClassicCom>, IDropSource> {
public:
    HRESULT STDMETHODCALLTYPE QueryContinueDrag(BOOL escape,DWORD keys) override {
        if(escape || (GetAsyncKeyState(VK_ESCAPE)&0x8001)) return DRAGDROP_S_CANCEL;
        return (keys&MK_LBUTTON) ? S_OK : DRAGDROP_S_DROP;
    }
    HRESULT STDMETHODCALLTYPE GiveFeedback(DWORD) override { return DRAGDROP_S_USEDEFAULTCURSORS; }
};

extern "C" __declspec(dllexport) HRESULT WINAPI DragEntry(HWND source,const wchar_t* path,DWORD* effect) {
    *effect=DROPEFFECT_NONE;
    ComPtr<IShellItem> item;
    HRESULT hr=SHCreateItemFromParsingName(path,nullptr,IID_PPV_ARGS(&item));
    if(FAILED(hr)) return hr;
    ComPtr<IDataObject> data;
    hr=item->BindToHandler(nullptr,BHID_DataObject,IID_PPV_ARGS(&data));
    if(FAILED(hr)) return hr;
    FORMATETC format{static_cast<CLIPFORMAT>(RegisterClipboardFormatW(L"Preferred DropEffect")),nullptr,DVASPECT_CONTENT,-1,TYMED_HGLOBAL};
    STGMEDIUM medium{};
    medium.tymed=TYMED_HGLOBAL;
    medium.hGlobal=GlobalAlloc(GMEM_MOVEABLE,sizeof(DWORD));
    if(!medium.hGlobal) return E_OUTOFMEMORY;
    auto preferred=static_cast<DWORD*>(GlobalLock(medium.hGlobal));
    if(!preferred) { ReleaseStgMedium(&medium); return E_OUTOFMEMORY; }
    *preferred=DROPEFFECT_LINK;
    GlobalUnlock(medium.hGlobal);
    if(FAILED(data->SetData(&format,&medium,TRUE))) ReleaseStgMedium(&medium);
    auto gesture=Microsoft::WRL::Make<ShelfDragSource>();
    if(!gesture) return E_OUTOFMEMORY;
    GetAsyncKeyState(VK_ESCAPE);
    return SHDoDragDrop(source,data.Get(),gesture.Get(),DROPEFFECT_LINK|DROPEFFECT_COPY,effect);
}

// Supply one premultiplied, top-down BGRA frame to the desktop compositor.
extern "C" __declspec(dllexport) BOOL WINAPI PresentSurface(HWND window, int w, int h, const BYTE* pixels, int stride) {
    BITMAPINFO info{};
    info.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);
    info.bmiHeader.biWidth=w;
    info.bmiHeader.biHeight=-h;
    info.bmiHeader.biPlanes=1;
    info.bmiHeader.biBitCount=32;
    HDC dc=CreateCompatibleDC(nullptr);
    if(!dc) return FALSE;
    void* bits=nullptr;
    HBITMAP image=CreateDIBSection(dc,&info,DIB_RGB_COLORS,&bits,nullptr,0);
    BOOL ok=FALSE;
    if(image) {
        for(int y=0;y<h;++y) memcpy(static_cast<BYTE*>(bits)+y*w*4,pixels+y*stride,w*4);
        auto previous=SelectObject(dc,image);
        POINT origin{};
        SIZE size{w,h};
        BLENDFUNCTION blend{AC_SRC_OVER,0,255,AC_SRC_ALPHA};
        ok=UpdateLayeredWindow(window,nullptr,nullptr,&size,dc,&origin,0,&blend,ULW_ALPHA);
        SelectObject(dc,previous);
        DeleteObject(image);
    }
    DeleteDC(dc);
    return ok;
}

struct SatelliteLayer {
    HDC dc;
    HBITMAP image;
    HGDIOBJ previous;
    SIZE size;
};
// One premultiplied DIB per animated window, shared directly with GDI+.
extern "C" __declspec(dllexport) SatelliteLayer* WINAPI CreateSatelliteLayer(int width,int height,void** pixels) {
    BITMAPINFO info{};
    info.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);
    info.bmiHeader.biWidth=width;
    info.bmiHeader.biHeight=-height;
    info.bmiHeader.biPlanes=1;
    info.bmiHeader.biBitCount=32;
    HDC dc=CreateCompatibleDC(nullptr);
    if(!dc) return nullptr;
    HBITMAP image=CreateDIBSection(dc,&info,DIB_RGB_COLORS,pixels,nullptr,0);
    if(!image) { DeleteDC(dc); return nullptr; }
    auto previous=SelectObject(dc,image);
    auto layer=new(std::nothrow) SatelliteLayer{dc,image,previous,{width,height}};
    if(!layer) { SelectObject(dc,previous); DeleteObject(image); DeleteDC(dc); }
    return layer;
}
extern "C" __declspec(dllexport) BOOL WINAPI MoveSatelliteLayer(SatelliteLayer* layer,HWND window,int x,int y) {
    POINT target{x,y}, origin{};
    BLENDFUNCTION blend{AC_SRC_OVER,0,255,AC_SRC_ALPHA};
    return UpdateLayeredWindow(window,nullptr,&target,&layer->size,layer->dc,&origin,0,&blend,ULW_ALPHA);
}
extern "C" __declspec(dllexport) void WINAPI FreeSatelliteLayer(SatelliteLayer* layer) {
    SelectObject(layer->dc,layer->previous);
    DeleteObject(layer->image);
    DeleteDC(layer->dc);
    delete layer;
}

static BOOL CALLBACK locateView(HWND root, LPARAM result) {
    HWND view=FindWindowExW(root,nullptr,L"SHELLDLL_DefView",nullptr);
    HWND list=view ? FindWindowExW(view,nullptr,L"SysListView32",L"FolderView") : nullptr;
    if (!list) return TRUE;
    *reinterpret_cast<HWND*>(result)=view;
    return FALSE;
}

extern "C" __declspec(dllexport) HWND WINAPI DesktopHost() {
    HWND view=nullptr;
    EnumWindows(locateView,reinterpret_cast<LPARAM>(&view));
    return view;
}

extern "C" __declspec(dllexport) HICON WINAPI FileIcon(const wchar_t* path,int pixels) {
    SHFILEINFOW info{};
    if (!SHGetFileInfoW(path,0,&info,sizeof(info),SHGFI_SYSICONINDEX|SHGFI_ICON|SHGFI_ADDOVERLAYS|SHGFI_OVERLAYINDEX)) return nullptr;
    ComPtr<IImageList> images;
    HICON result=nullptr;
    int size=pixels<=32 ? SHIL_LARGE : SHIL_EXTRALARGE;
    if (SUCCEEDED(SHGetImageList(size,IID_PPV_ARGS(&images)))) {
        unsigned index=static_cast<unsigned>(info.iIcon);
        images->GetIcon(index&0x00ffffff,ILD_TRANSPARENT|INDEXTOOVERLAYMASK(index>>24),&result);
    }
    if (!result) return info.hIcon;
    DestroyIcon(info.hIcon);
    return result;
}

struct DesktopItem {
    PITEMID_CHILD id = nullptr;
    POINT point{};
    ~DesktopItem() { CoTaskMemFree(id); }
};

static bool intersects(RECT a, RECT b) {
    RECT intersection;
    return IntersectRect(&intersection, &a, &b) != FALSE;
}

// Coordinates from IFolderView are relative to the desktop list view.
// Include the label and the space on either side of the icon image.
static RECT footprint(POINT p, POINT step) {
    return {p.x-step.x/3, p.y-4, p.x+step.x*2/3, p.y+step.y-4};
}

static HRESULT openDesktopView(ComPtr<IFolderView>& view, HWND& list) {
    ComPtr<IShellWindows> windows;
    HRESULT hr = CoCreateInstance(CLSID_ShellWindows,nullptr,CLSCTX_LOCAL_SERVER,IID_PPV_ARGS(&windows));
    if (FAILED(hr)) return hr;
    VARIANT location{}, unused{};
    location.vt = VT_I4; location.lVal = CSIDL_DESKTOP;
    long hwnd;
    ComPtr<IDispatch> dispatch;
    hr = windows->FindWindowSW(&location,&unused,SWC_DESKTOP,&hwnd,SWFO_NEEDDISPATCH,&dispatch);
    if (hr != S_OK || !dispatch) return E_FAIL;
    ComPtr<IServiceProvider> services;
    ComPtr<IShellBrowser> browser;
    ComPtr<IShellView> shell;
    if (FAILED(hr=dispatch.As(&services)) ||
        FAILED(hr=services->QueryService(SID_STopLevelBrowser,IID_PPV_ARGS(&browser))) ||
        FAILED(hr=browser->QueryActiveShellView(&shell)) || FAILED(hr=shell.As(&view))) return hr;
    HWND parent;
    if (FAILED(hr=shell->GetWindow(&parent))) return hr;
    list=FindWindowExW(parent,nullptr,L"SysListView32",nullptr);
    return list ? S_OK : E_FAIL;
}

static HRESULT readDesktopGrid(IFolderView* view, POINT& step, std::vector<DesktopItem>& items) {
    int count=0;
    HRESULT hr;
    if (FAILED(hr=view->GetSpacing(&step)) || FAILED(hr=view->ItemCount(SVGIO_ALLVIEW,&count))) return hr;
    if (step.x<=0 || step.y<=0 || count<0) return E_FAIL;
    items=std::vector<DesktopItem>(count);
    for (int i=0;i<count;++i) {
        auto& item=items[i];
        if (FAILED(hr=view->Item(i,&item.id)) || FAILED(hr=view->GetItemPosition(item.id,&item.point))) return hr;
    }
    return S_OK;
}

static LONG gridPhase(LONG offset, LONG spacing) { return (offset%spacing+spacing)%spacing; }

static bool pausedAutoArrange;

static HRESULT setAutoArrange(IFolderView* view, bool enabled) {
    ComPtr<IFolderView2> settings;
    HRESULT hr=view->QueryInterface(IID_PPV_ARGS(&settings));
    if (FAILED(hr)) return hr;
    return settings->SetCurrentFolderFlags(FWF_AUTOARRANGE,enabled?FWF_AUTOARRANGE:0);
}

static HRESULT pauseAutoArrange(IFolderView* view) {
    HRESULT before=view->GetAutoArrange();
    if (before!=S_OK) return before;
    HRESULT hr=setAutoArrange(view,false);
    if (SUCCEEDED(hr)) pausedAutoArrange=true;
    return hr;
}

static HRESULT resumeAutoArrange(IFolderView* view) {
    if (!pausedAutoArrange) return S_FALSE;
    HRESULT hr=view->GetAutoArrange();
    if (hr==S_FALSE) {
        hr=setAutoArrange(view,true);
        if (SUCCEEDED(hr) && view->GetAutoArrange()!=S_OK) hr=E_FAIL;
    }
    if (SUCCEEDED(hr)) pausedAutoArrange=false;
    return hr;
}

extern "C" __declspec(dllexport) int WINAPI RestoreDesktopSorting() {
    if (!pausedAutoArrange) return S_FALSE;
    ComPtr<IFolderView> view;
    HWND list;
    HRESULT hr=openDesktopView(view,list);
    return FAILED(hr) ? hr : resumeAutoArrange(view.Get());
}

static HRESULT clearCorner(RECT panel, RECT work, int mode, int* collisions) {
    ComPtr<IFolderView> view;
    HWND list;
    HRESULT hr=openDesktopView(view,list);
    if (FAILED(hr)) return hr;
    HRESULT arranging=view->GetAutoArrange();
    if (arranging==S_OK) pausedAutoArrange=false;
    if (!IsWindowVisible(list)) { *collisions=0; return S_OK; }
    POINT origin{},step{};
    if (!ClientToScreen(list,&origin)) return E_FAIL;
    RECT reserved=panel;
    OffsetRect(&reserved,-origin.x,-origin.y);
    std::vector<DesktopItem> items;
    if (FAILED(hr=readDesktopGrid(view.Get(),step,items))) return hr;
    std::vector<POINT> occupied;
    std::vector<int> blocked;
    for (int i=0;i<static_cast<int>(items.size());++i) {
        occupied.push_back(items[i].point);
        if (intersects(footprint(items[i].point,step),reserved)) blocked.push_back(i);
    }
    *collisions=static_cast<int>(blocked.size());
    if (!mode || blocked.empty()) return S_OK;
    if (FAILED(arranging)) return arranging;
    if (arranging==S_OK) {
        // Changing this Explorer preference requires a deliberate tray menu action.
        if (mode!=2) return S_FALSE;
        if (FAILED(hr=pauseAutoArrange(view.Get()))) return hr;
        hr=clearCorner(panel,work,1,collisions);
        if (FAILED(hr) || *collisions>0) {
            HRESULT resumed=resumeAutoArrange(view.Get());
            if (FAILED(resumed)) return resumed;
        }
        return hr;
    }
    OffsetRect(&work,-origin.x,-origin.y);
    std::vector<PCUITEMID_CHILD> ids;
    std::vector<POINT> targets;
    for (int i : blocked) {
        POINT best{};
        long long distance=(std::numeric_limits<long long>::max)();
        // Follow the existing desktop grid phase; prefer the nearest free cell.
        POINT start={work.left+gridPhase(items[i].point.x-work.left,step.x),
                     work.top+gridPhase(items[i].point.y-work.top,step.y)};
        for (LONG x=start.x;x<work.right;x+=step.x) for (LONG y=start.y;y<work.bottom;y+=step.y) {
            POINT p{x,y}; auto box=footprint(p,step);
            if (box.left<work.left || box.right>work.right || box.bottom>work.bottom || intersects(box,reserved)) continue;
            bool taken=std::any_of(occupied.begin(),occupied.end(),[&](POINT q){return intersects(box,footprint(q,step));});
            if (taken) continue;
            long long dx=x-items[i].point.x,dy=y-items[i].point.y;
            if (dx*dx+dy*dy<distance) { best=p; distance=dx*dx+dy*dy; }
        }
        if (distance==(std::numeric_limits<long long>::max)()) return S_OK;
        ids.push_back(items[i].id); targets.push_back(best); occupied[i]=best;
    }
    hr=view->SelectAndPositionItems(static_cast<UINT>(ids.size()),ids.data(),targets.data(),SVSI_POSITIONITEM);
    if (FAILED(hr)) return hr;
    // Confirm Explorer accepted the positions before displaying the shelf.
    *collisions=0;
    for (auto& item : items) {
        POINT actual;
        if (FAILED(hr=view->GetItemPosition(item.id,&actual))) return hr;
        if (intersects(footprint(actual,step),reserved)) ++*collisions;
    }
    return S_OK;
}

extern "C" __declspec(dllexport) int WINAPI CheckCorner(RECT panel, RECT work, int mode, int* collisions) {
    try { return clearCorner(panel,work,mode,collisions); }
    catch (...) { return E_FAIL; }
}

static HRESULT organizeDesktop(RECT panel, RECT work) {
    ComPtr<IFolderView> view;
    HWND list;
    HRESULT hr=openDesktopView(view,list);
    if (FAILED(hr)) return hr;
    if (!IsWindowVisible(list)) return HRESULT_FROM_WIN32(ERROR_NOT_READY);
    if ((hr=view->GetAutoArrange())!=S_FALSE) return FAILED(hr) ? hr : S_FALSE;

    POINT origin{},step{};
    if (!ClientToScreen(list,&origin)) return E_FAIL;
    OffsetRect(&panel,-origin.x,-origin.y);
    OffsetRect(&work,-origin.x,-origin.y);
    const RECT reserved{panel.left-4,work.top,work.right,panel.bottom+4};
    std::vector<DesktopItem> items;
    if (FAILED(hr=readDesktopGrid(view.Get(),step,items))) return hr;

    std::vector<PCUITEMID_CHILD> ids;
    std::vector<POINT> previous,targets;
    std::vector<RECT> fixed;
    for (const auto& item : items) {
        if (PtInRect(&work,item.point)) {
            ids.push_back(item.id);
            previous.push_back(item.point);
        } else {
            fixed.push_back(footprint(item.point,step));
        }
    }
    if (ids.empty()) return S_OK;

    // Keep Explorer's view order and grid origin. Choose every destination before moving any item.
    POINT start{work.left+gridPhase(previous.front().x-work.left,step.x),
                work.top+gridPhase(previous.front().y-work.top,step.y)};
    for (LONG x=start.x;x<work.right && targets.size()<ids.size();x+=step.x) {
        for (LONG y=start.y;y<work.bottom && targets.size()<ids.size();y+=step.y) {
            POINT target{x,y};
            RECT cell=footprint(target,step);
            if (cell.right>work.right || cell.bottom>work.bottom || intersects(cell,reserved)) continue;
            if (std::any_of(fixed.begin(),fixed.end(),[&](const RECT& box){return intersects(cell,box);})) continue;
            targets.push_back(target);
        }
    }
    if (targets.size()!=ids.size()) return HRESULT_FROM_WIN32(ERROR_INSUFFICIENT_BUFFER);
    if (std::equal(targets.begin(),targets.end(),previous.begin(),[](POINT a,POINT b){return a.x==b.x && a.y==b.y;}))
        return S_OK;

    ComPtr<IFolderView2> settings;
    if (FAILED(hr=view.As(&settings)) || FAILED(hr=settings->SetRedraw(FALSE))) return hr;
    UINT count=static_cast<UINT>(ids.size());
    hr=view->SelectAndPositionItems(count,ids.data(),targets.data(),SVSI_POSITIONITEM);
    if (SUCCEEDED(hr)) {
        for (UINT i=0;i<count;++i) {
            POINT actual;
            if (FAILED(hr=view->GetItemPosition(ids[i],&actual))) break;
            if (actual.x!=targets[i].x || actual.y!=targets[i].y) { hr=E_FAIL; break; }
        }
    }
    if (FAILED(hr)) view->SelectAndPositionItems(count,ids.data(),previous.data(),SVSI_POSITIONITEM);
    HRESULT resumed=settings->SetRedraw(TRUE);
    return FAILED(hr) ? hr : resumed;
}

extern "C" __declspec(dllexport) int WINAPI OrganizeDesktop(RECT panel, RECT work) {
    try { return organizeDesktop(panel,work); }
    catch (...) { return E_FAIL; }
}
