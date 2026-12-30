using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using Accessibility;
namespace Yichuang {
public partial class Desktop {
    // Chromium hosts sometimes publish only a rendering pane to UIA, but expose
    // the active editor through MSAA + IAccessible2. Never read a page/document.
    [ComImport,Guid("6D5140C1-7436-11CE-8034-00AA006009FA"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface InputServices {
        [PreserveSig]int QueryService(ref Guid service,ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object obj);
    }
    // IAccessible2::uniqueID follows IDispatch (4), IAccessible (21), and
    // the first 13 IA2 methods. COM wrappers can change between focus probes.
    [ComImport,Guid("E89F726E-C4F4-4C19-BB19-B647D7FA8478"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface EditorIdentity {
        void _VtblGap1_25();
        [PreserveSig]int RelationCount(out int count);
        [PreserveSig]int Relation(int index,out EditorRelation relation);
        void _VtblGap2_11();
        [PreserveSig]int UniqueId(out int id);
        void _VtblGap3_3();
        [PreserveSig]int Attributes([MarshalAs(UnmanagedType.BStr)]out string value);
    }
    [ComImport,Guid("7CDF86EE-C3DA-496A-BDA4-281B336E1FDC"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface EditorRelation {
        [PreserveSig]int Kind([MarshalAs(UnmanagedType.BStr)]out string kind);
        void LocalName();
        [PreserveSig]int Count(out int count);
        [PreserveSig]int Target(int index,[MarshalAs(UnmanagedType.IUnknown)]out object target);
    }
    static EditorIdentity RendererIdentity(IAccessible node){
        var services=node as InputServices;object obj;var service=typeof(IAccessible).GUID;var iid=typeof(EditorIdentity).GUID;
        if(services==null||services.QueryService(ref service,ref iid,out obj)!=0)return null;
        return obj as EditorIdentity;
    }
    static int RendererId(IAccessible node){
        int id;var identity=RendererIdentity(node);
        return identity!=null&&identity.UniqueId(out id)==0?id:0;
    }
    // IAccessibleText (AccessibleText.idl), in ABI order. Unused slots are not called.
    [ComImport,Guid("24FD2FFB-3AAD-4A08-8335-A3AD89C0FB4B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface EditorText {
        void AddSelection();void Attributes();
        [PreserveSig]int Caret(out int offset);
        [PreserveSig]int Extents(int offset,int space,out int x,out int y,out int width,out int height);
        [PreserveSig]int Selections(out int count);
        void OffsetAtPoint();
        [PreserveSig]int Selection(int index,out int start,out int end);
        [PreserveSig]int Read(int start,int end,[MarshalAs(UnmanagedType.BStr)]out string text);
        void Before();void After();void At();void Remove();void SetCaret();void SetSelection();
        [PreserveSig]int Length(out int length);
    }
    [DllImport("oleacc.dll")]static extern int AccessibleObjectFromWindow(IntPtr hwnd,uint id,ref Guid guid,[MarshalAs(UnmanagedType.Interface)]out object obj);
    [DllImport("oleacc.dll")]static extern int AccessibleChildren(IAccessible obj,int start,int count,[Out,MarshalAs(UnmanagedType.LPArray,SizeParamIndex=2)]object[] children,out int n);
    [DllImport("oleacc.dll")]static extern int WindowFromAccessibleObject(IAccessible node,out IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string name,string caption);
    static Rect AccessibleCaret(InputField field){
        try{
            var h=ActiveChild(field.Origin);if(h==IntPtr.Zero)return Rect.Empty;
            object obj;var guid=typeof(IAccessible).GUID;
            if(AccessibleObjectFromWindow(h,0xfffffff8,ref guid,out obj)!=0)return Rect.Empty;
            var node=obj as IAccessible;
            if(node==null||Convert.ToInt32(node.get_accRole(0))!=7)return Rect.Empty;
            int x,y,width,height;node.accLocation(out x,out y,out width,out height,0);
            if(width<0||width>24||height<6||height>120)return Rect.Empty;
            var box=new Rect(x,y,Math.Max(1,width),height);
            if(field.Bounds.Contains(box)&&ActiveChild(field.Origin)==h)return box;
        }catch(COMException){}catch(InvalidCastException){}catch(ArgumentException){}
        return Rect.Empty;
    }
    // A per-process-lifetime hint, not a cached editor: follow live focus and
    // verify ownership/state again on every probe. Never retain HWNDs or text.
    enum FocusRoute { ActivePane, SinglePane, Host }
    static readonly Dictionary<string,FocusRoute> focusRoutes=new Dictionary<string,FocusRoute>();
    static IAccessible FocusedTextNode(IntPtr origin,IntPtr focus,string app,out FocusRoute route,out bool suggestion){
        const string renderer="Chrome_RenderWidgetHostHWND";
        FocusRoute first;
        lock(focusRoutes)focusRoutes.TryGetValue(app,out first);
        route=first;suggestion=false;
        for(int i=-1;i<3;i++){
            if(i==(int)first)continue;
            route=i<0?first:(FocusRoute)i;
            try{
                var pane=focus;
                if(route==FocusRoute.Host)pane=origin;
                else if(route==FocusRoute.SinglePane){
                    pane=FindWindowEx(origin,IntPtr.Zero,renderer,null);
                    if(pane==IntPtr.Zero||pane==focus||FindWindowEx(origin,pane,renderer,null)!=IntPtr.Zero)continue;
                }else if(pane==origin)continue;
                if(pane==IntPtr.Zero||!IsWindowVisible(pane))continue;
                var node=FocusFromPane(pane,route==FocusRoute.Host?24:1,out suggestion);
                if(node!=null)return node;
            }catch(COMException){}catch(NotSupportedException){}
        }
        return null;
    }
    static IAccessible FocusFromPane(IntPtr origin,int limit,out bool suggestion){
        suggestion=false;
        object root;var guid=typeof(IAccessible).GUID;
        if(AccessibleObjectFromWindow(origin,0xfffffffc,ref guid,out root)!=0||!(root is IAccessible))return null;
        var queue=new Queue<IAccessible>();queue.Enqueue((IAccessible)root);
        // Follow focus from the outer panes, not every node of a conversation.
        for(int step=0;queue.Count>0&&step<limit;step++){
            var parent=queue.Dequeue();var focus=parent.accFocus as IAccessible;
            for(int level=0;level<10&&focus!=null;level++){
                int focusedRole=Convert.ToInt32(focus.get_accRole(0));
                // Chromium exposes autocomplete/search fields as ROLE_SYSTEM_COMBOBOX
                // instead of ROLE_SYSTEM_TEXT. A choice-only list is not an editor.
                if(focusedRole==42||focusedRole==46&&PlainRenderer(focus))return focus;
                if(focusedRole==34){suggestion=true;return SuggestionOwner(focus);}
                if(focusedRole==41||focusedRole==43)break;
                var nested=focus.accFocus as IAccessible;
                if(nested==focus||nested==parent)break;
                focus=nested;
            }
            int role=Convert.ToInt32(parent.get_accRole(0));
            if(step+1==limit||role==42||role==15||role==41||role==43)continue;
            int count;var nodes=new object[16];
            if(AccessibleChildren(parent,0,nodes.Length,nodes,out count)<0)continue;
            for(int j=0;j<count;j++)if(nodes[j] is IAccessible)queue.Enqueue((IAccessible)nodes[j]);
        }
        return null;
    }
    // A highlighted option may own accessibility focus while typing. Follow
    // only its list's unique controlledBy relationship, never a sibling search.
    static IAccessible SuggestionOwner(IAccessible option){
        int state=Convert.ToInt32(option.get_accState(0));
        if((state&4)==0||(state&0x20018001)!=0)return null;
        var list=option.accParent as IAccessible;
        for(int i=0;i<3&&list!=null&&Convert.ToInt32(list.get_accRole(0))==20;i++)list=list.accParent as IAccessible;
        if(list==null||Convert.ToInt32(list.get_accRole(0))!=33)return null;
        var id=RendererIdentity(list);int count;
        if(id==null||id.RelationCount(out count)!=0||count<1||count>12)return null;
        IAccessible owner=null;
        for(int i=0;i<count;i++){
            EditorRelation r;string kind;int n;object obj;
            if(id.Relation(i,out r)!=0||r==null||r.Kind(out kind)!=0)return null;
            if(kind!="controlledBy")continue;
            if(owner!=null||r.Count(out n)!=0||n!=1||r.Target(0,out obj)!=0)return null;
            owner=obj as IAccessible;
            if(owner==null||Convert.ToInt32(owner.get_accRole(0))!=46||!PlainRenderer(owner))return null;
        }
        IntPtr source,target;
        return owner!=null&&WindowFromAccessibleObject(option,out source)==0&&WindowFromAccessibleObject(owner,out target)==0&&source==target?owner:null;
    }
    static bool ReadableRenderer(int state,bool suggestion){
        // A list relationship can authorize preview only, never a write.
        return suggestion?(state&0x100200)==0x100200&&(state&0x20018041)==0:SafeTextState(state);
    }
    static bool SafeTextState(int state){
        // Focused + focusable, not protected, unavailable, read-only, invisible or offscreen.
        return (state&0x100004)==0x100004&&(state&0x20018041)==0;
    }
    static InputProvider RendererProvider(IntPtr origin,int pid,string app,InputPolicy policy,bool focusedEdit=false){
        var focus=ActiveChild(origin);
        bool embedded=SurfaceClass(origin).StartsWith("Chrome_WidgetWin_",StringComparison.Ordinal)||
            focus!=IntPtr.Zero&&SurfaceClass(focus)=="Chrome_RenderWidgetHostHWND"||FeishuApp(app);
        if(!embedded&&(!focusedEdit||focus==IntPtr.Zero))return null;
        try{
            // On non-Chromium toolkits use only the already verified input focus.
            FocusRoute route=FocusRoute.ActivePane;
            bool suggestion;
            var node=embedded?FocusedTextNode(origin,focus,app,out route,out suggestion):FocusFromPane(focus,1,out suggestion);
            if(node==null||suggestion&&!embedded)return null;
            int state=Convert.ToInt32(node.get_accState(0));IntPtr hwnd;
            if((state&0x20000000)!=0){policy.Private=true;return null;}
            if(!ReadableRenderer(state,suggestion)||WindowFromAccessibleObject(node,out hwnd)!=0||GetAncestor(hwnd,2)!=origin)return null;
            if(focus!=IntPtr.Zero&&focus!=origin&&SurfaceClass(focus)=="Chrome_RenderWidgetHostHWND"&&hwnd!=focus)return null;
            if(privateField.IsMatch(node.get_accName(0)+" "+node.get_accDescription(0))){policy.Private=true;return null;}
            var services=node as InputServices;object obj;var service=typeof(IAccessible).GUID;var iid=typeof(EditorText).GUID;
            if(services==null||services.QueryService(ref service,ref iid,out obj)!=0)return null;
            var text=obj as EditorText;if(text==null)return null;
            int x,y,width,height,n,caret;node.accLocation(out x,out y,out width,out height,0);
            WindowBounds bounds;
            if(width<24||height<8||!GetWindowRect(origin,out bounds)||!new Rect(bounds.Left,bounds.Top,bounds.Right-bounds.Left,bounds.Bottom-bounds.Top).IntersectsWith(new Rect(x,y,width,height)))return null;
            int id=RendererId(node);if(id==0||text.Length(out n)!=0||n<0)return null;
            var field=new InputField{Origin=origin,App=app,Process=pid,ProviderPid=Pid(hwnd),Id=new[]{hwnd.ToInt32(),id},Renderer=true,Suggestion=suggestion,Bounds=new Rect(x,y,width,height)};
            if(text.Caret(out caret)==0&&caret>=0&&caret<=n){
                field.HasSuffix=caret<n;
                if(text.Extents(caret,0,out x,out y,out width,out height)==0&&height>0&&field.Bounds.IntersectsWith(new Rect(x,y,1,height)))field.Caret=new Rect(x,y,1,height);
                else if(caret>0&&text.Extents(caret-1,0,out x,out y,out width,out height)==0&&width>0&&height>0&&field.Bounds.IntersectsWith(new Rect(x,y,width,height)))field.Caret=new Rect(x+width-1,y,1,height);
            }
            if(suggestion&&field.Caret.IsEmpty)return null;
            if(embedded)lock(focusRoutes){
                if(focusRoutes.Count>=64&&!focusRoutes.ContainsKey(app))focusRoutes.Clear();
                focusRoutes[app]=route;
            }
            return new InputProvider{Field=field,Editor=text,Node=node};
        }catch(COMException){}catch(InvalidCastException){}catch(InvalidOperationException){}catch(NotSupportedException){}catch(ArgumentException){}
        return null;
    }
    static bool PlainRenderer(IAccessible node){
        // Only ordinary form controls can skip the preview. A contenteditable
        // may change visually without notifying the app's internal draft model.
        string attributes;var identity=RendererIdentity(node);
        if(identity==null||identity.Attributes(out attributes)!=0||string.IsNullOrEmpty(attributes))return false;
        return System.Text.RegularExpressions.Regex.IsMatch(attributes,@"(?:^|;)tag:(?:input|textarea)(?:;|$)");
    }
    static bool SimpleRendererContent(IAccessible node){
        int children=node.accChildCount;if(children==0)return true;
        if(children<1||children>16)return false;
        for(int i=1;i<=children;i++){
            var child=node.get_accChild(i) as IAccessible;
            if(child==null||Convert.ToInt32(child.get_accRole(0))!=41)return false;
        }
        return true;
    }
    static InputSnapshot ReadRenderer(InputField field,EditorText text,IAccessible node){
        int n,count,start,end;
        if(!ReadableRenderer(Convert.ToInt32(node.get_accState(0)),field.Suggestion)||text.Length(out n)!=0||n<=0||n>16000||text.Selections(out count)!=0)return null;
        bool verified=true;
        if(count==0){
            // A confirmed empty selection can still be translated as a whole
            // when the provider has no caret offset. Never infer a writable span.
            if(text.Caret(out start)!=0||start<0||start>n){verified=false;start=0;}
            end=start;
        }
        else if(count!=1||text.Selection(0,out start,out end)!=0)return null;
        if(start>end){int temp=start;start=end;end=temp;}
        if(start<0||end>n)return null;
        string value;if(text.Read(0,n,out value)!=0||string.IsNullOrEmpty(value)||value.Length!=n)return null;
        var selected=start==end?value:value.Substring(start,end-start);
        if(selected.Contains("\uFFFC"))return null;
        bool plain=false,writable=false;
        try{
            plain=PlainRenderer(node);
            writable=!field.Suggestion&&verified&&!value.Contains("\uFFFC")&&node.get_accValue(0)==value&&(plain||SimpleRendererContent(node));
        }catch(COMException){}catch(ArgumentException){}catch(NotSupportedException){}
        if(!ReadableRenderer(Convert.ToInt32(node.get_accState(0)),field.Suggestion))return null;
        return new InputSnapshot{Field=field,Value=value,Start=start,End=end,Text=selected,Writable=writable,Enhanced=true,ConfirmOnly=!plain};
    }
    static bool RendererActive(InputField field){
#if TESTING
        if(field.TestWindow!=null)return field.TestWindow();
#endif
        return GetForegroundWindow()==field.Origin;
    }
    static InputSnapshot WriteRenderer(InputProvider provider,InputSnapshot expected,string next,CancellationToken token){
        var field=expected.Field;var node=provider.Node;
        if(node==null||field.Suggestion||!field.Same(provider.Field)||!expected.Writable||next.Length>16000||next.Contains("\0")||!expected.Matches(provider.Capture()))return null;
        if(!RendererActive(field)||Pid(field.Origin)!=field.Process||!SafeTextState(Convert.ToInt32(node.get_accState(0)))||node.get_accValue(0)!=expected.Value)return null;
        token.ThrowIfCancellationRequested();node.set_accValue(0,next);
        // Renderer notifications are asynchronous. Read back; never repeat a write.
        for(int i=0;i<6;i++){
            Thread.Sleep(35);token.ThrowIfCancellationRequested();
            if(!RendererActive(field)||!SafeTextState(Convert.ToInt32(node.get_accState(0))))return null;
            if(node.get_accValue(0)!=next)continue;
            var current=RendererProvider(field.Origin,field.Process,field.App,new InputPolicy{Enhanced=true},true);
            if(current==null||!field.Same(current.Field)||!RendererActive(field))return null;
            var now=current.Capture();
            if(now!=null&&now.Writable&&now.Value==next)return now;
        }
        return null;
    }
}
}
