// ourdive: a screen-control tool for one PC and one Windows account that keeps no records (Claude Code calls it as a stdio MCP server).
// There is no code that writes files, the event log or temp folders. The only file it opens is one secret read by put_secret.
// The approach follows the Windows part of openJiuwen computer-use (a42ba92, Apache-2.0); see NOTICE.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Automation;
using Microsoft.Win32;

class Fail : Exception { public Fail(string m) : base(m) { } }

static partial class Dive
{
    static readonly JavaScriptSerializer J = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    static Dictionary<string, AutomationElement> refs = new Dictionary<string, AutomationElement>();
    static IntPtr refsWin = IntPtr.Zero;

    static int Main(string[] args)
    {
        // On an unhandled exception, exit at once so nothing goes to Windows Error Reporting or the event log
        AppDomain.CurrentDomain.UnhandledException += (s, e) => Environment.Exit(70);
        SetErrorMode(0x0003);
        if (args.Length > 0 && args[0] == "--fingerprint") { Console.WriteLine(Fingerprint()); return 0; }
        if (!Owner()) { Console.Error.WriteLine("ourdive: this build runs only on the PC and account it was built for"); return 3; }
        SetProcessDPIAware();
        if (args.Length > 0 && args[0] == "--check") { Console.WriteLine("owner ok, locked=" + Locked()); return 0; }
        if (args.Length > 0 && args[0] == "--selftest") return SelfTest();
        var inp = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        var outp = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        outp.AutoFlush = true;
        string line;
        while ((line = inp.ReadLine()) != null)
        {
            if (line.Trim().Length == 0) continue;
            Dictionary<string, object> req;
            try { req = J.Deserialize<Dictionary<string, object>>(line); }
            catch { req = null; }
            // A line of "null" deserializes to null and used to crash Handle
            if (req == null) { outp.WriteLine(J.Serialize(Reply(null, null, "parse error"))); continue; }
            var resp = Handle(req);
            if (resp != null) outp.WriteLine(J.Serialize(resp));
        }
        return 0;
    }

    // ---- Build lock: compare only a hash of the account SID and MachineGuid. The raw values are never stored
    static string Fingerprint()
    {
        string sid = WindowsIdentity.GetCurrent().User.Value, guid;
        using (var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
            guid = (string)k.GetValue("MachineGuid");
        using (var h = SHA256.Create())
            return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes("ourdive|" + sid + "|" + guid))).Replace("-", "");
    }
    static bool Owner() { try { return Bind.H.Length == 64 && Fingerprint() == Bind.H; } catch { return false; } }

    // ---- Locked: if the input desktop is not Default (lock screen, UAC), real input does not get through
    internal static bool Locked()
    {
        if (Environment.GetEnvironmentVariable("OURDIVE_TEST_LOCKED") == "1") return true; // test only: pretend locked (can only make it refuse more)
        IntPtr d = OpenInputDesktop(0, false, 0x0001);
        if (d == IntPtr.Zero) return true;
        try
        {
            var b = new StringBuilder(256); int n;
            if (!GetUserObjectInformation(d, 2, b, b.Capacity * 2, out n) || !string.Equals(b.ToString(), "Default", StringComparison.OrdinalIgnoreCase)) return true;
        }
        finally { CloseDesktop(d); }
        // The lock screen (LockApp) can sit on top of the Default desktop, so the check above misses it
        IntPtr fg = GetForegroundWindow(); uint pid;
        if (fg == IntPtr.Zero) return true;
        GetWindowThreadProcessId(fg, out pid);
        try { var name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; return name == "LockApp" || name == "LogonUI"; }
        catch (ArgumentException) { return true; }
    }

    // ---- MCP (JSON-RPC 2.0, one message per line)
    static Dictionary<string, object> Reply(object id, object result, string error)
    {
        var r = new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id } };
        if (error != null) r["error"] = new Dictionary<string, object> { { "code", -32600 }, { "message", error } };
        else r["result"] = result;
        return r;
    }
    static Dictionary<string, object> D(params object[] kv)
    {
        var d = new Dictionary<string, object>();
        for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
        return d;
    }
    static Dictionary<string, object> Handle(Dictionary<string, object> req)
    {
        object id; req.TryGetValue("id", out id);
        if (id == null) return null; // notifications get no reply
        string m = req.ContainsKey("method") ? req["method"] as string : "";
        var p = (req.ContainsKey("params") ? req["params"] as Dictionary<string, object> : null) ?? new Dictionary<string, object>();
        switch (m)
        {
            case "initialize":
                return Reply(id, D("protocolVersion", p.ContainsKey("protocolVersion") ? p["protocolVersion"] : "2024-11-05",
                    "capabilities", D("tools", D()), "serverInfo", D("name", "ourdive", "version", "0.1")), null);
            case "ping": return Reply(id, D(), null);
            case "tools/list": return Reply(id, D("tools", Tools()), null);
            case "tools/call":
                var a = (p.ContainsKey("arguments") ? p["arguments"] as Dictionary<string, object> : null) ?? new Dictionary<string, object>();
                string text; bool bad = false;
                try { text = Call(p.ContainsKey("name") ? p["name"] as string : "", a); }
                catch (Fail e) { text = e.Message; bad = true; }
                catch (ElementNotAvailableException) { text = "element is gone: read again"; bad = true; }
                catch (Exception e) { text = e.GetType().Name + ": " + e.Message; bad = true; }
                return Reply(id, D("content", new object[] { D("type", "text", "text", Mask(text)) }, "isError", bad), null);
            default: return Reply(id, null, "method not found: " + m);
        }
    }
    static object T(string name, string desc, params string[] props)
    {
        var pr = new Dictionary<string, object>(); var req = new List<string>();
        foreach (var s in props) { var x = s.Split(':'); pr[x[0]] = D("type", x[1]); if (x.Length > 2) req.Add(x[0]); }
        return D("name", name, "description", desc, "inputSchema", D("type", "object", "properties", pr, "required", req.ToArray()));
    }
    static object[] Tools()
    {
        return new object[] {
            T("windows", "Visible windows: hwnd pid class \"title\". filter is a title regex.", "filter:string"),
            T("read", "Elements in a window. The eN at the start of each line is the ref for the other tools (from the last read). Password field values are not read. Works while the screen is locked.", "hwnd:integer:req", "max:integer"),
            T("click", "Press through accessibility (Invoke, Toggle, Select, Expand). Works while locked. Compares window state before and after and returns what changed; fails if nothing changed (it may already have been pressed, so read and decide whether to press again). On a classic Win32 button, after a 'delegate error' with no change within 1 s it sends BM_CLICK once more, so if the first press lands more than 1 s late the button can be pressed twice.", "ref:string:req"),
            T("set_value", "Put text in a value field and read it back to confirm. Works while locked.", "ref:string:req", "text:string:req"),
            T("select", "Pick an option by name in a list box and confirm. Works while locked.", "ref:string:req", "option:string:req"),
            T("put_secret", "Takes only a secret name, reads <name>.txt from the secret folder (first line the value, second line 'host: address' or 'exe: program name'), and puts it in the field only if the field belongs to that address (https) or program. Returns only the length. The value is shown as [masked] in everything returned afterwards.", "ref:string:req", "name:string:req"),
            T("real_click", "Real mouse click at the center of the element. If the screen is locked: 'locked: cannot do this'.", "ref:string:req"),
            T("real_type", "Real keystrokes into the focused field. If the screen is locked: 'locked: cannot do this'.", "text:string:req"),
            T("key", "Send one key to the last window read (hwnd) as window messages (PostMessage). name is only Enter, Home, End, Up, Down, Tab or Esc (no characters). With ref, focus moves to that element first (if focus cannot be moved, nothing is sent). Not refused while locked, but tested only with a simulated lock. It only sends, so check the result with read.", "hwnd:integer:req", "name:string:req", "ref:string"),
        };
    }
    static string S(Dictionary<string, object> a, string k)
    {
        object v; if (!a.TryGetValue(k, out v) || v == null) throw new Fail(k + " is missing");
        return Convert.ToString(v);
    }
    static AutomationElement Ref(Dictionary<string, object> a)
    {
        AutomationElement e; if (!refs.TryGetValue(S(a, "ref"), out e)) throw new Fail("no such ref: read first");
        return e;
    }
    static string Call(string name, Dictionary<string, object> a)
    {
        switch (name)
        {
            case "windows": return Windows(a.ContainsKey("filter") ? S(a, "filter") : "");
            case "read": return Read(new IntPtr(Convert.ToInt64(S(a, "hwnd"))), a.ContainsKey("max") ? Convert.ToInt32(a["max"]) : 400);
            case "click": return Click(Ref(a));
            case "set_value": return SetValue(Ref(a), S(a, "text"));
            case "select": return Select(Ref(a), S(a, "option"));
            case "put_secret": return PutSecret(Ref(a), S(a, "name"));
            case "real_click": return RealClick(Ref(a));
            case "real_type": return RealType(S(a, "text"));
            case "key": return SendKey(new IntPtr(Convert.ToInt64(S(a, "hwnd"))), S(a, "name"), a.ContainsKey("ref") ? Ref(a) : null);
            default: throw new Fail("no such tool: " + name);
        }
    }

    // ---- Window list
    static string Windows(string filter)
    {
        var sb = new StringBuilder(); var rx = new Regex(filter, RegexOptions.IgnoreCase);
        EnumWindows((h, l) =>
        {
            if (!IsWindowVisible(h)) return true;
            var t = new StringBuilder(512); GetWindowText(h, t, t.Capacity);
            if (t.Length == 0 || !rx.IsMatch(t.ToString())) return true;
            var c = new StringBuilder(256); GetClassName(h, c, c.Capacity); uint pid; GetWindowThreadProcessId(h, out pid);
            sb.Append(h.ToInt64()).Append(' ').Append(pid).Append(' ').Append(c).Append(" \"").Append(t).Append("\"\n");
            return true;
        }, IntPtr.Zero);
        return sb.Length > 0 ? sb.ToString() : "no matching window";
    }

    // ---- Read: fetch all properties with one cached FindAll (no per-element queries)
    class Node { public AutomationElement E; public string Type, Name, Id, Value, State; public bool Pw; }
    static readonly AutomationProperty[] Props = {
        AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.AutomationIdProperty,
        AutomationElement.IsEnabledProperty, AutomationElement.IsPasswordProperty, ValuePattern.ValueProperty,
        TogglePattern.ToggleStateProperty, SelectionItemPattern.IsSelectedProperty, ExpandCollapsePattern.ExpandCollapseStateProperty };
    static object Cached(AutomationElement e, AutomationProperty p)
    {
        var v = e.GetCachedPropertyValue(p, true);
        return v == AutomationElement.NotSupported ? null : v;
    }
    static List<Node> Scan(AutomationElement root)
    {
        var cr = new CacheRequest(); foreach (var p in Props) cr.Add(p);
        AutomationElementCollection all;
        using (cr.Activate()) all = root.FindAll(TreeScope.Descendants, Condition.TrueCondition);
        var list = new List<Node>();
        foreach (AutomationElement e in all)
        {
            var ct = Cached(e, AutomationElement.ControlTypeProperty) as ControlType;
            // Mask secrets here, before Cut and newline replacement, so a truncated part cannot leak
            var n = new Node { E = e, Type = ct == null ? "?" : ct.ProgrammaticName.Replace("ControlType.", ""), Name = Mask((Cached(e, AutomationElement.NameProperty) as string) ?? ""),
                Id = (Cached(e, AutomationElement.AutomationIdProperty) as string) ?? "", Pw = Equals(Cached(e, AutomationElement.IsPasswordProperty), true) };
            n.Value = n.Pw ? null : Mask(Cached(e, ValuePattern.ValueProperty) as string);
            var st = new List<string>();
            var tg = Cached(e, TogglePattern.ToggleStateProperty); if (tg != null) st.Add(tg.ToString() == "On" ? "on" : "off");
            if (Equals(Cached(e, SelectionItemPattern.IsSelectedProperty), true)) st.Add("selected");
            var ex = Cached(e, ExpandCollapsePattern.ExpandCollapseStateProperty); if (ex != null && ex.ToString() == "Expanded") st.Add("expanded");
            if (Equals(Cached(e, AutomationElement.IsEnabledProperty), false)) st.Add("disabled");
            n.State = string.Join(" ", st);
            list.Add(n);
        }
        return list;
    }
    static string Cut(string s) { return s.Length > 200 ? s.Substring(0, 200) + "…" : s; }
    static string Read(IntPtr h, int max)
    {
        var root = AutomationElement.FromHandle(h);
        refs.Clear(); refsWin = h;
        var sb = new StringBuilder(); int k = 0;
        List<Node> nodes;
        for (int i = 0; ; i++)   // COMException while the page is changing: read again
        {
            try { nodes = Scan(root); break; }
            catch (COMException) { if (i >= 5) throw; }
            Thread.Sleep(100);
        }
        foreach (var n in nodes)
        {
            if (n.Name.Length == 0 && string.IsNullOrEmpty(n.Value) && n.Id.Length == 0 && n.State.Length == 0 && !n.Pw) continue;
            if (k >= max) { sb.Append("… cut at max ").Append(max).Append('\n'); break; }
            string r = "e" + (++k); refs[r] = n.E;
            sb.Append(r).Append(' ').Append(n.Type).Append(" \"").Append(Cut(n.Name).Replace("\n", " ")).Append('"');
            if (n.Id.Length > 0) sb.Append(" #").Append(n.Id);
            if (n.Pw) sb.Append(" (password field)");
            else if (!string.IsNullOrEmpty(n.Value)) sb.Append(" = \"").Append(Cut(n.Value).Replace("\n", " ")).Append('"');
            if (n.State.Length > 0) sb.Append(" [").Append(n.State).Append(']');
            sb.Append('\n');
        }
        return k == 0 ? "no readable elements" : sb.ToString();
    }

    // ---- Before/after check: did the set of (type, name, value, state) in the window change
    // In a browser, buttons outside the page (media control, extensions) come and go by themselves.
    // Counting them as "changed" reported a dead button as pressed, so frame buttons are ignored when the window has a page.
    static HashSet<string> SigOnce()
    {
        var win = AutomationElement.FromHandle(refsWin);
        Func<Node, string> key = n => n.Type + "|" + n.Name + "|" + n.Value + "|" + n.State;
        var page = win.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "RootWebArea"));
        if (page == null) return new HashSet<string>(Scan(win).Select(key));
        var set = new HashSet<string>(Scan(win).Where(n => n.Type != "Button").Select(key));
        set.UnionWith(Scan(page).Select(key));
        return set;
    }
    static HashSet<string> Sig()
    {
        if (refsWin == IntPtr.Zero) throw new Fail("read first");
        // Right after a press Chrome may be rebuilding its element tree and throw COMException: read again
        for (int i = 0; ; i++)
        {
            try { return SigOnce(); }
            catch (COMException) { if (i >= 5) throw; }
            catch (ElementNotAvailableException) { if (i >= 5) throw; }
            Thread.Sleep(30);
        }
    }
    static string WaitChange(HashSet<string> before, int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        do
        {
            var now = Sig();
            if (!now.SetEquals(before))
            {
                var add = now.Except(before).Take(4).Select(x => "+" + Cut(x)); var del = before.Except(now).Take(4).Select(x => "-" + Cut(x));
                return string.Join("; ", add.Concat(del).ToArray());
            }
            Thread.Sleep(30);
        } while (DateTime.UtcNow < until);
        return null;
    }
    static T Pat<T>(AutomationElement e, AutomationPattern p) where T : BasePattern
    {
        object o; return e.TryGetCurrentPattern(p, out o) ? (T)o : null;
    }

    // Test only: simulate a delegate error (1409) before or after the press
    static void TestW32(string when) { if (Environment.GetEnvironmentVariable("OURDIVE_TEST_W32") == when) throw new System.ComponentModel.Win32Exception(1409); }
    static string Click(AutomationElement e)
    {
        var before = Sig(); string how = "";
        var inv = Pat<InvokePattern>(e, InvokePattern.Pattern);
        var tg = Pat<TogglePattern>(e, TogglePattern.Pattern);
        var si = Pat<SelectionItemPattern>(e, SelectionItemPattern.Pattern);
        var ec = Pat<ExpandCollapsePattern>(e, ExpandCollapsePattern.Pattern);
        string late = "";
        try
        {
            if (tg != null) { how = "Toggle"; tg.Toggle(); }
            else if (inv != null) { how = "Invoke"; TestW32("before"); inv.Invoke(); TestW32("after"); }
            else if (si != null) { how = "Select"; si.Select(); }
            else if (ec != null) { how = "Expand/Collapse"; if (ec.Current.ExpandCollapseState == ExpandCollapseState.Expanded) ec.Collapse(); else ec.Expand(); }
            else throw new Fail("element cannot be pressed through accessibility: use real_click");
        }
        // On a locked session the managed UIA proxy for classic Win32 buttons cannot move focus and throws an unrelated Win32Exception (1409 etc.).
        // The error can come after the press has landed (sending BM_CLICK at once would press twice), so wait 1 s for a change and send BM_CLICK only if nothing changed
        catch (System.ComponentModel.Win32Exception x)
        {
            late = "(delegate error " + x.NativeErrorCode + ") ";
            var hw = new IntPtr(e.Current.NativeWindowHandle);
            if (inv != null && hw != IntPtr.Zero)
            {
                var d0 = WaitChange(before, 1000);
                if (d0 != null) return how + " " + late + "done (not sent again), changed: " + d0;
                if (PostMessage(hw, 0x00F5, IntPtr.Zero, IntPtr.Zero)) late += "no change within 1 s, sent again as BM_CLICK (if the first press landed late, it may have been pressed twice) ";
            }
        }
        catch (TimeoutException) { late = "(no answer: timed out) "; }
        var diff = WaitChange(before, late.Length > 0 ? 5000 : 2000);
        if (diff == null) throw new Fail(how + " " + late + "sent, but the window state did not change: cannot count it as done. It may already have been pressed: read to check before pressing again");
        return how + " " + late + "done, changed: " + diff;
    }

    static ValuePattern Editable(AutomationElement e)
    {
        var vp = Pat<ValuePattern>(e, ValuePattern.Pattern);
        if (vp == null) throw new Fail("element does not take a value (no ValuePattern): use real_type");
        if (vp.Current.IsReadOnly) throw new Fail("read-only field");
        return vp;
    }
    static bool Poll(Func<bool> ok, int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        do { if (ok()) return true; Thread.Sleep(20); } while (DateTime.UtcNow < until);
        return false;
    }
    // RichEdit (Character Map and others) returns the value with a trailing \r
    static string Now(ValuePattern vp) { return (vp.Current.Value ?? "").TrimEnd('\r', '\n'); }
    static string SetValue(AutomationElement e, string text)
    {
        var vp = Editable(e); vp.SetValue(text);
        if (!Poll(() => Now(vp) == text.TrimEnd('\r', '\n'), 1500)) throw new Fail("set, but the value read back differs");
        return "set, confirmed by reading back (" + text.Length + " chars)";
    }

    static string Select(AutomationElement e, string option)
    {
        var ec = Pat<ExpandCollapsePattern>(e, ExpandCollapsePattern.Pattern);
        if (ec != null) try { ec.Expand(); } catch (InvalidOperationException) { }
        var cond = new PropertyCondition(AutomationElement.NameProperty, option);
        AutomationElement item = null;
        Poll(() => (item = e.FindFirst(TreeScope.Descendants, cond)) != null, 1000);
        if (item == null) { if (ec != null) try { ec.Collapse(); } catch (InvalidOperationException) { } throw new Fail("not in the list"); }
        var si = Pat<SelectionItemPattern>(item, SelectionItemPattern.Pattern);
        if (si == null) throw new Fail("item cannot be selected (no SelectionItemPattern)");
        si.Select();
        if (ec != null) try { ec.Collapse(); } catch (InvalidOperationException) { }
        var vp = Pat<ValuePattern>(e, ValuePattern.Pattern);
        bool ok = Poll(() => si.Current.IsSelected && (vp == null || vp.Current.Value == option || e.Current.Name == option), 1500);
        if (!ok) throw new Fail("selected, but reading back shows a different item");
        return "selected, confirmed by reading back";
    }

    // ---- Secrets: take only a name, read the value from a file and put it only in the field. Return only the length
    static string SecretDir()
    {
        var d = Environment.GetEnvironmentVariable("OURDIVE_SECRET_DIR");
        return string.IsNullOrEmpty(d) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ourdive", "secrets") : d;
    }
    // Secrets this process has put: kept in memory only and masked in everything returned
    static readonly List<string> secrets = new List<string>();
    static string Mask(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        foreach (var x in secrets) s = s.Replace(x, "[masked]");   // longest first (sorted when added)
        return s;
    }
    static string PutSecret(AutomationElement e, string name)
    {
        if (!Regex.IsMatch(name, "^[A-Za-z0-9_-]{1,64}$")) throw new Fail("name must be letters, digits, _ or - (up to 64)");
        var path = Path.Combine(SecretDir(), name + ".txt");
        if (!File.Exists(path)) throw new Fail("no secret file with that name: " + name);
        byte[] b = File.ReadAllBytes(path);
        int start = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0;
        string[] lines = Encoding.UTF8.GetString(b, start, b.Length - start).Split('\n');
        Array.Clear(b, 0, b.Length);
        string v = lines[0].TrimEnd('\r');
        var m = Regex.Match(lines.Length > 1 ? lines[1].Trim() : "", @"^(host|exe):\s*(\S+)$", RegexOptions.IgnoreCase);
        if (!m.Success) throw new Fail("the secret file has no 'host: address' or 'exe: program name' on its second line: not put");
        if (v.Length < 4) throw new Fail("secret is shorter than 4 chars: not put");
        string where = m.Groups[2].Value, why;
        if (m.Groups[1].Value.ToLowerInvariant() == "exe")
        {
            string pn = System.Diagnostics.Process.GetProcessById(e.Current.ProcessId).ProcessName;
            why = string.Equals(pn, Regex.Replace(where, @"\.exe$", "", RegexOptions.IgnoreCase), StringComparison.OrdinalIgnoreCase) ? null : "the field belongs to " + pn + ", not " + where;
        }
        else why = PageCheck(e, where);
        if (why != null) throw new Fail("not put: " + why);
        var vp = Editable(e);
        if (!secrets.Contains(v)) { secrets.Add(v); secrets.Sort((x, y) => y.Length - x.Length); }
        int len = v.Length; bool pw = e.Current.IsPassword;
        vp.SetValue(v);
        // Many apps return mask characters of the same length for password fields, so check the length there
        bool ok = Poll(() => { var now = Now(vp); return pw ? now.Length == len : now == v; }, 1500);
        v = null;
        if (!ok) throw new Fail("put, but could not confirm by reading back (length " + len + ")");
        return "put, " + len + " chars" + (pw ? " (password field: checked by length)" : " (checked by value)");
    }

    // ---- Target check (host): find the address bar outside the page document (in the browser frame) so a page cannot fake one.
    // Chrome hides https:// and www. when the bar has no focus, so trust the document (RootWebArea) URL only when its host matches the frame address bar
    static string PageCheck(AutomationElement e, string target)
    {
        var edits = new List<AutomationElement>();
        FrameEdits(AutomationElement.FromHandle(refsWin), edits, 0);
        if (edits.Count != 1) throw new Fail("not put: could not single out the address bar in the browser frame (" + edits.Count + " found)");
        // Documents around the field: the innermost (may be an iframe) and the outermost (the tab document)
        string inner = null, outer = null;
        for (var a = TreeWalker.ControlViewWalker.GetParent(e); a != null; a = TreeWalker.ControlViewWalker.GetParent(a))
            if (a.Current.ControlType == ControlType.Document) { var u = Val(a); if (inner == null) inner = u ?? ""; outer = u; }
        if (outer == null) return "the field is not inside a web page (address bar or similar)";
        return HostCheck(target, Val(edits[0]), outer, inner);
    }
    static string Val(AutomationElement a) { var vp = Pat<ValuePattern>(a, ValuePattern.Pattern); return vp == null ? null : vp.Current.Value; }
    static void FrameEdits(AutomationElement el, List<AutomationElement> edits, int depth)
    {
        if (depth > 40) return;
        for (var c = TreeWalker.ControlViewWalker.GetFirstChild(el); c != null; c = TreeWalker.ControlViewWalker.GetNextSibling(c))
        {
            var ct = c.Current.ControlType;
            if (ct == ControlType.Document) continue;   // do not look inside page documents
            if (ct == ControlType.Edit) edits.Add(c); else FrameEdits(c, edits, depth + 1);
        }
    }
    // null means OK to put; otherwise the reason for refusing
    static string HostCheck(string target, string omni, string topDoc, string fieldDoc)
    {
        target = target.Trim().TrimEnd('.').ToLowerInvariant();
        Uri top, fld;
        if (!Uri.TryCreate(topDoc ?? "", UriKind.Absolute, out top)) return "could not read the tab document address";
        if (!Uri.TryCreate(fieldDoc ?? "", UriKind.Absolute, out fld)) return "could not read the address of the document holding the field";
        foreach (var u in new[] { top, fld })
        {
            string h = u.Host.TrimEnd('.').ToLowerInvariant();
            if (h != target && !h.EndsWith("." + target)) return "address " + h + " is not " + target;
            bool local = h == "localhost" || h == "127.0.0.1";
            if (u.Scheme != "https" && !(u.Scheme == "http" && local)) return "not https (" + u.Scheme + ")";
        }
        // The frame address bar and the tab document must point to the same place (refuse if the user is typing in the bar or it cannot be told)
        omni = (omni ?? "").Trim();
        bool shown = Regex.IsMatch(omni, "^[a-zA-Z][a-zA-Z0-9+.-]*://");
        Uri o;
        if (!Uri.TryCreate(shown ? omni : "https://" + omni, UriKind.Absolute, out o)) return "could not read the address bar text as an address";
        string oh = o.Host.ToLowerInvariant(), th = top.Host.ToLowerInvariant();
        if (shown ? (o.Scheme != top.Scheme || oh != th) : (oh != th && "www." + oh != th)) return "address bar (" + oh + ") and tab document (" + th + ") differ";
        return null;
    }
    static int SelfTest()
    {
        const string T = "bank.example";
        var cases = new[] {
            // expected (true = put), target, address bar, tab document, field document
            new object[] { true, T, "bank.example/login", "https://bank.example/login", null },
            new object[] { true, T, "bank.example/a", "https://www.bank.example/a", null },
            new object[] { true, T, "login.bank.example", "https://login.bank.example/", null },
            new object[] { true, "Bank.Example", "https://bank.example/x", "https://bank.example/x", null },
            new object[] { true, "127.0.0.1", "127.0.0.1:8734/page.html", "http://127.0.0.1:8734/page.html", null },
            new object[] { false, T, "evil-bank.example", "https://evil-bank.example/", null },
            new object[] { false, T, "bank.example.evil.test", "https://bank.example.evil.test/", null },
            new object[] { false, T, "bank.example@evil.test", "https://bank.example@evil.test/", null },
            new object[] { false, T, "bank.example", "http://bank.example/", null },
            new object[] { false, T, "http://bank.example/", "https://bank.example/", null },
            new object[] { false, T, "bank.example", null, null },
            new object[] { false, T, "bank.example", "https://bank.example/", "https://evil.test/" },
            new object[] { false, T, "bank.example", "https://bank.example/", "" },
            new object[] { false, "evil.test", "bank.example", "https://evil.test/", null },
            new object[] { false, T, "로그인", "https://bank.example/", null },
            new object[] { false, "localhost", "localhost.evil.test", "http://localhost.evil.test/", null },
            new object[] { false, T, "bank.example", "file:///C:/bank.example/a.html", null },
        };
        int bad = 0;
        foreach (var c in cases)
        {
            var why = HostCheck((string)c[1], (string)c[2], (string)c[3], (string)(c[4] ?? c[3]));
            if ((why == null) != (bool)c[0]) { bad++; Console.WriteLine("FAIL " + c[2] + " | " + c[3] + " | " + c[4] + " → " + (why ?? "put")); }
        }
        Console.WriteLine(bad == 0 ? "selftest ok " + cases.Length : "selftest failed " + bad);
        return bad;
    }

    // ---- Real input: if locked, say so at once instead of failing silently
    static void NeedUnlocked() { if (Locked()) throw new Fail("locked: cannot do this. Real mouse and keyboard input does not get through while the screen is locked. Use the accessibility tools (click, set_value, select)"); }
    static string RealClick(AutomationElement e)
    {
        NeedUnlocked();
        var r = e.Current.BoundingRectangle;
        if (r.IsEmpty || r.Width < 1) throw new Fail("element is not visible on screen");
        var before = Sig();
        int x = (int)(r.Left + r.Width / 2), y = (int)(r.Top + r.Height / 2);
        SetForegroundWindow(refsWin);
        // If the top window at that point is not the one that was read, we would click someone else's window: stop
        if (GetForegroundWindow() != refsWin || GetAncestor(WindowFromPoint(new POINT { X = x, Y = y }), 2) != refsWin)
            throw new Fail("another window covers that point or the window could not be brought to front: not clicked");
        if (!SetCursorPos(x, y)) throw new Fail("could not move the mouse");
        var ins = new[] { Mouse(0x0002), Mouse(0x0004) };
        if (SendInput(2, ins, Marshal.SizeOf(typeof(INPUT))) != 2) throw new Fail("Windows blocked the input (SendInput failed)");
        var diff = WaitChange(before, 2000);
        if (diff == null) throw new Fail("clicked, but the window state did not change within 2 s: cannot count it as done. It may already have been pressed: read to check before pressing again");
        return "real click done, changed: " + diff;
    }
    static string RealType(string text)
    {
        NeedUnlocked();
        // Type only when the foreground window is the last one read (so text does not go into someone else's window)
        if (refsWin == IntPtr.Zero || GetForegroundWindow() != refsWin) throw new Fail("the foreground window is not the last window read: not typed (use real_click on the field first)");
        var ins = new List<INPUT>();
        foreach (char ch in text) { ins.Add(Key(ch, 0x0004)); ins.Add(Key(ch, 0x0004 | 0x0002)); }
        uint sent = SendInput((uint)ins.Count, ins.ToArray(), Marshal.SizeOf(typeof(INPUT)));
        if (sent != ins.Count) throw new Fail("Windows blocked the input (" + sent + "/" + ins.Count + ")");
        var f = AutomationElement.FocusedElement; var vp = f == null ? null : Pat<ValuePattern>(f, ValuePattern.Pattern);
        if (vp == null || f.Current.IsPassword) return "sent (" + text.Length + " chars), could not read the focused field to confirm";
        if (!Poll(() => (vp.Current.Value ?? "").Contains(text), 1500)) throw new Fail("sent, but the text does not show in the focused field");
        return "typed, confirmed in the focused field (" + text.Length + " chars)";
    }

    // ---- Key: post WM_KEYDOWN/WM_KEYUP straight to the window. Not real input, so it is not refused while locked. No character keys
    static readonly Dictionary<string, int[]> KeyMap = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase) {
        { "Enter", new[] { 13, 0x1C } }, { "Home", new[] { 36, 0x147 } }, { "End", new[] { 35, 0x14F } },
        { "Up", new[] { 38, 0x148 } }, { "Down", new[] { 40, 0x150 } }, { "Tab", new[] { 9, 0x0F } }, { "Esc", new[] { 27, 0x01 } } };
    static string SendKey(IntPtr h, string name, AutomationElement focus)
    {
        int[] k;
        if (!KeyMap.TryGetValue(name, out k)) throw new Fail("cannot send that key: only Enter, Home, End, Up, Down, Tab, Esc");
        if (refsWin == IntPtr.Zero || h != refsWin) throw new Fail("hwnd is not the last window read: read that window first");
        if (focus != null && !focus.Current.HasKeyboardFocus)
        {
            focus.SetFocus();
            if (!Poll(() => focus.Current.HasKeyboardFocus, 1000)) throw new Fail("could not move focus: not sent");
        }
        long scan = (long)k[1] << 16;
        if (!PostMessage(h, 0x0100, new IntPtr(k[0]), new IntPtr(1 | scan)) || !PostMessage(h, 0x0101, new IntPtr(k[0]), new IntPtr(0xC0000001L | scan)))
            throw new Fail("could not post to the window (PostMessage failed)");
        return "sent " + name + (focus != null ? " (after moving focus)" : "");
    }

    // ---- Win32
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint f, bool inherit, uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr h, int index, StringBuilder buf, int len, out int need);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }
    static INPUT Mouse(uint flags) { var i = new INPUT { type = 0 }; i.u.mi.flags = flags; return i; }
    static INPUT Key(char c, uint flags) { var i = new INPUT { type = 1 }; i.u.ki.scan = c; i.u.ki.flags = flags; return i; }
}
