#include <windows.h>
#include <shlobj.h>
#include <exdisp.h>
#include <shlguid.h>
#include <vector>
#include <limits>
#include <algorithm>
#include <wrl/client.h>

using Microsoft::WRL::ComPtr;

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

static HRESULT clearCorner(RECT panel, RECT work, int mode, int* collisions) {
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
    ComPtr<IFolderView> view;
    if (FAILED(hr=dispatch.As(&services)) ||
        FAILED(hr=services->QueryService(SID_STopLevelBrowser,IID_PPV_ARGS(&browser))) ||
        FAILED(hr=browser->QueryActiveShellView(&shell)) || FAILED(hr=shell.As(&view))) return hr;
    HWND parent;
    if (FAILED(hr=shell->GetWindow(&parent))) return hr;
    HWND list=FindWindowExW(parent,nullptr,L"SysListView32",nullptr);
    if (!list) return E_FAIL;
    if (!IsWindowVisible(list)) { *collisions=0; return S_OK; }
    POINT origin{};
    if (!ClientToScreen(list,&origin)) return E_FAIL;
    OffsetRect(&panel,-origin.x,-origin.y); OffsetRect(&work,-origin.x,-origin.y);
    POINT step{};
    int count=0;
    if (FAILED(hr=view->GetSpacing(&step)) || FAILED(hr=view->ItemCount(SVGIO_ALLVIEW,&count))) return hr;
    if (step.x<=0 || step.y<=0 || count<0) return E_FAIL;
    std::vector<DesktopItem> items(count);
    std::vector<POINT> occupied;
    std::vector<int> blocked;
    for (int i=0;i<count;++i) {
        auto& item=items[i];
        if (FAILED(hr=view->Item(i,&item.id)) || FAILED(hr=view->GetItemPosition(item.id,&item.point))) return hr;
        occupied.push_back(item.point);
        if (intersects(footprint(item.point,step),panel)) blocked.push_back(i);
    }
    *collisions=static_cast<int>(blocked.size());
    if (!mode || blocked.empty()) return S_OK;
    if (view->GetAutoArrange()!=S_FALSE) {
        // Changing this Explorer preference requires a deliberate tray menu action.
        if (mode!=2) return S_FALSE;
        ComPtr<IFolderView2> settings;
        if (FAILED(hr=view.As(&settings)) || FAILED(hr=settings->SetCurrentFolderFlags(FWF_AUTOARRANGE,0))) return hr;
        return clearCorner(panel,work,1,collisions);
    }
    std::vector<PCUITEMID_CHILD> ids;
    std::vector<POINT> targets;
    for (int i : blocked) {
        POINT best{};
        long long distance=(std::numeric_limits<long long>::max)();
        // Follow the existing desktop grid phase; prefer the nearest free cell.
        auto phase=[](LONG x,LONG spacing) { return (x%spacing+spacing)%spacing; };
        POINT start={work.left+phase(items[i].point.x-work.left,step.x),
                     work.top+phase(items[i].point.y-work.top,step.y)};
        for (LONG x=start.x;x<work.right;x+=step.x) for (LONG y=start.y;y<work.bottom;y+=step.y) {
            POINT p{x,y}; auto box=footprint(p,step);
            if (box.left<work.left || box.right>work.right || box.bottom>work.bottom || intersects(box,panel)) continue;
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
        if (intersects(footprint(actual,step),panel)) ++*collisions;
    }
    return S_OK;
}

extern "C" __declspec(dllexport) int WINAPI CheckCorner(RECT panel, RECT work, int mode, int* collisions) {
    try { return clearCorner(panel,work,mode,collisions); }
    catch (...) { return E_FAIL; }
}
