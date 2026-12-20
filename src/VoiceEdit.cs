using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Accessibility;

// Some providers report the outer document through UIA, but expose the
// actual editor through MSAA. Follow accFocus only. Do not enumerate the
// application's content or request names, values or selection text.
internal sealed class VoiceEdit
{
    [DllImport("oleacc.dll")]
    static extern int AccessibleObjectFromWindow(IntPtr hwnd,uint objectId,ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IAccessible result);

    readonly IAccessible owner;
    readonly int child;
    VoiceEdit(IAccessible owner,int child){this.owner=owner;this.child=child;}

    internal static VoiceEdit Capture(IntPtr focus)
    {
        const uint Client=0xfffffffc;
        Guid id=typeof(IAccessible).GUID;
        IAccessible root;
        if(AccessibleObjectFromWindow(focus,Client,ref id,out root)!=0)return null;
        return Follow(root);
    }
    internal static VoiceEdit Follow(IAccessible node)
    {
        for(int depth=0;node!=null && depth<8;depth++){
            object next=node.accFocus;
            // A simple element is identified by a child id relative to
            // its parent. CHILDID_SELF (0) identifies the object itself.
            if(next is int || Object.ReferenceEquals(next,node)){
                int id=next is int?(int)next:0;
                if(id<0)return null;
                return new VoiceEdit(node,id);
            }
            node=next as IAccessible;
        }
        return null;
    }
    // Two COM queries may return different wrappers for the same editor.
    // Recheck the original live object, even when the document id is unchanged.
    internal bool SameChild(VoiceEdit other){return other!=null && child==other.child;}

    internal bool StillFocused(out bool password)
    {
        password=false;
        object raw=owner.get_accState(child);
        if(raw==null)return false;
        var state=(AccessibleStates)Convert.ToInt32(raw);
        password=(state&AccessibleStates.Protected)!=0;
        const AccessibleStates blocked=AccessibleStates.Unavailable|AccessibleStates.ReadOnly|
            AccessibleStates.Invisible|AccessibleStates.Offscreen;
        return !password && (state&blocked)==0 && (state&AccessibleStates.Focused)!=0 &&
            Convert.ToInt32(owner.get_accRole(child))==(int)AccessibleRole.Text;
    }
}
