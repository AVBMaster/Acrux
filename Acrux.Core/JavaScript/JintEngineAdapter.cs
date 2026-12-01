#if !USE_MULTIPLE_JS_ENGINE
using Acornima.Ast;
using Jint;
using Jint.Native;
using Jint.Runtime;
using Jint.Runtime.Descriptors;
using Jint.Runtime.Interop;

namespace Acrux.Core.JavaScript;

/// <summary>
/// In-process Jint adapter used when the browser runs without a separate
/// JsEngineHost process (<c>UseMultipleJsEngine=false</c>). CLR host objects
/// are exposed to JS through Jint's interop layer directly, so DOM/window
/// bindings are plain method calls instead of IPC round-trips.
/// </summary>
public class JintEngineAdapter : IJavaScriptEngineAdapter, IDisposable
{
    private readonly Engine _engine;
    private readonly Dictionary<string, object?> _hostGlobals = new();
    private readonly object _cbLock = new();
    private int _nextCbId = 1;
    private bool _disposed;

    public JsEngineType EngineType => JsEngineType.Jint;
    public bool SupportsHostObjects => true;
    public bool SupportsES6Proxy => true;
    public object? InnerEngine => _engine;

    public event Action<string, string>? OnConsoleLog;

    public JintEngineAdapter()
    {
        _engine = new Engine(options =>
        {
            options.Strict(false);
            // A host method that refuses — an index outside the rule list, a rule text the
            // grammar rejects, a replaceSync on a sheet the page did not construct — has to
            // reach the page as a JavaScript error it can catch, the way a DOMException does.
            // Jint's default bubbles the CLR exception to the host instead, which aborts the
            // whole script: one refused call silently took every later statement with it.
            // The one exception is Jint's own: a JavaScriptException only escapes a host method
            // when that method re-entered script and the page threw, and that value is already
            // the error the page raised. Turning it into a CLR exception's message would mint a
            // second Error and lose the object identity the reference keeps (DOM 4 §4.7.1,
            // measured: nextNode() re-raised the very TypeError the filter threw).
            options.Interop.ExceptionHandler = e => e is not JavaScriptException;
            // A DOM object has no own properties: every member the page reads is inherited from
            // its interface prototype, which is what 'Object.keys(document.body)' and a 'for..in'
            // over an element answer on the reference (measured: an empty list). The host members
            // stay readable — they are the implementation of those members — they just are not
            // reported as own, which is exactly how the interface objects look. One interface is the
            // exception: a Location carries its members on the object itself, and the page enumerates
            // them from there (measured: 'Object.keys(location)' is the fourteen names).
            options.Interop.ObjectWrapperReportedPropertyKeys = (engine, target) =>
                target is IDomEnumerableHost enumerable ? DomOwnKeys.Of(enumerable.__domOwnKeys)
                    : target is IDomPrototypeHost ? System.Array.Empty<JsValue>() : null;
            // DOM §2.8 reaches the JavaScript side here: one CLR object has to be one JavaScript
            // object for as long as it lives. Jint's default is a ring of the eight most recently
            // wrapped targets, so a node the page still held could arrive a second time as a new
            // object — '===' false, and the prototype and the JS properties the page put on the
            // first one gone with it.
            options.Interop.TrackObjectWrapperIdentity = true;
            // A host object is stamped with the prototype of its DOM interface as it is wrapped, so
            // 'el instanceof Element' and everything the prototypes carry answers on the first read.
            options.Interop.WrapObjectHandler = (engine, target, type) =>
            {
                var wrapper = ObjectWrapper.Create(engine, target, type);
                if (target is IDomPrototypeHost host && wrapper != null)
                    DomPrototypeStamp.Apply(engine, wrapper, host);
                return wrapper;
            };
            // The host values whose platform interface is a sequence — 'object?[]', which is how
            // DocumentHost exposes document.adoptedStyleSheets — have to reach the page as an
            // Array: a plain CLR array arrives as an array-like, so 'Array.isArray' answers
            // false on a value the specification calls a sequence.
            options.Interop.ObjectConverters.Add(new SheetSequenceConverter());
            options.Interop.ClrExceptionErrorDecorator = (engine, error, ex) =>
            {
                // A DOMException names itself; the older hosts that refuse through a plain CLR
                // exception carry their DOMException name at the front of the message
                // ("IndexSizeError: …"). Either way it has to be lifted onto error.name, so a
                // script that switches on the name sees what a browser would give it.
                var message = ex.Message ?? "";
                string? name;
                if (ex is Acrux.Core.Dom.DOMException dom)
                {
                    name = dom.Name;
                }
                else
                {
                    int cut = message.IndexOf(": ", StringComparison.Ordinal);
                    if (cut <= 1 || cut > 24) return;
                    var head = message.Substring(0, cut);
                    if (!IsDomExceptionName(head)) return;
                    name = head;
                    // The name the host wrote at the front of its message belongs on error.name and
                    // not twice over: a page that prints 'e.name + ": " + e.message' would read
                    // "TypeError: TypeError: …" (measured — the reference message starts at the
                    // sentence, "Failed to execute 'getComputedStyle' on 'Window': …").
                    message = message.Substring(cut + 2);
                }
                error.FastSetProperty("name", new PropertyDescriptor(
                    JsValue.FromObject(engine, name),
                    PropertyFlag.ConfigurableEnumerableWritable));
                error.FastSetProperty("message", new PropertyDescriptor(
                    JsValue.FromObject(engine, message),
                    PropertyFlag.ConfigurableEnumerableWritable));
                // The engine's setup script gives DOMException its own prototype (one that still
                // descends from Error.prototype), so a refused call reports `e instanceof
                // DOMException` and `e.constructor.name === 'DOMException'` the way a browser does.
                // Jint hands the CLR exception over on the bare Error prototype, so move it across.
                if (engine.GetValue("DOMException") is { } ctor
                    && ctor.AsObject().GetOwnProperty("prototype").Value is { } domProto
                    && !domProto.IsUndefined())
                {
                    error.Prototype = domProto.AsObject();
                }
            };
        });
    }

    private static bool IsDomExceptionName(string name) => name switch
    {
        // The names a host method can put in front of its message to say which kind of error the
        // page should catch. The DOMException set, plus the plain JavaScript ones the IDL surfaces
        // for a wrong argument ('TypeError') or a value out of range ('RangeError').
        "IndexSizeError" or "HierarchyRequestError" or "NotFoundError" or "NotSupportedError"
        or "NotAllowedError" or "InvalidStateError" or "SyntaxError" or "TypeMismatchError"
        or "NetworkError" or "AbortError" or "SecurityError" or "InvalidAccessError"
        or "TypeError" or "RangeError" => true,
        _ => false,
    };

    /// <summary>Turns the host's sheet sequences into JavaScript arrays. Only a value that is
    /// an <c>object?[]</c> of sheet views is claimed, so the list interfaces the engine hands
    /// out as array-likes — a live collection, a rule list — keep the shape the page measures
    /// them with, and the identity of each sheet object is the one interop gives it.</summary>
    private sealed class SheetSequenceConverter : IObjectConverter
    {
        public bool TryConvert(Engine engine, object value, out JsValue? result)
        {
            result = null;
            // A CLR string array is a sequence the specification calls a JavaScript array
            // ('navigator.languages', an element's 'relList' tokens). Interop would otherwise hand
            // the page an array-like object, so 'Array.isArray' answers false on a real list.
            if (value is string[] strings)
            {
                var strs = new JsValue[strings.Length];
                for (int i = 0; i < strings.Length; i++)
                    strs[i] = JsValue.FromObject(engine, strings[i]);
                result = engine.Intrinsics.Array.ConstructFast(strs);
                return true;
            }
            if (value is not object?[] items) return false;
            foreach (var item in items)
                if (item is not null and not CssStyleSheetHost) return false;

            var values = new JsValue[items.Length];
            for (int i = 0; i < items.Length; i++)
                values[i] = JsValue.FromObject(engine, items[i]!);
            result = engine.Intrinsics.Array.ConstructFast(values);
            return true;
        }
    }

    /// <summary>
    /// Parsed bodies of the engine's own big scripts (the 1.2 MB DOM bootstrap above all
    /// else), shared across engines in the process. Jint's Prepared script is the parsed
    /// AST alone — evaluating it in an engine runs the program fresh against that engine's
    /// realm, which is exactly what a repeated bootstrap needs — while parsing the same
    /// text again costs over a second of the host loop per go. Only large sources are kept;
    /// page scripts are many and one-shot, and caching those would only grow the heap.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Prepared<Script>>
        SharedPreparedScripts = new();

    public void Execute(string code)
    {
        if (_disposed || string.IsNullOrEmpty(code)) return;
        try
        {
            if (code.Length >= 64 * 1024)
            {
                var prepared = SharedPreparedScripts.GetOrAdd(code, static s => Engine.PrepareScript(s));
                _engine.Execute(prepared);
            }
            else
            {
                _engine.Execute(code);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[JS Error] {ex.Message}");
        }
    }

    public object? Evaluate(string expression)
    {
        if (_disposed || string.IsNullOrEmpty(expression)) return null;
        try
        {
            return FromJsValue(_engine.Evaluate(expression));
        }
        catch
        {
            return null;
        }
    }

    public object? CallFunction(string functionName, params object?[] args)
    {
        if (_disposed) return null;
        try
        {
            return FromJsValue(_engine.Invoke(functionName, args));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Jint rethrows a JavaScriptException untouched when a host method it is waiting on
    /// throws one (Jint's own interop guard is 'e is not JavaScriptException'), so the error the
    /// page raised inside a callback can travel back out of the host method that asked for it.</summary>
    public object? CallFunctionPropagating(string functionName, params object?[] args)
    {
        if (_disposed) return null;
        try
        {
            return FromJsValue(_engine.Invoke(functionName, args));
        }
        catch (JavaScriptException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public void SetGlobal(string name, object? value)
    {
        if (_disposed || value == null) return;
        _engine.SetValue(name, ToJsValue(value));
        _hostGlobals[name] = value;
    }

    public void EmbedHostObject(string name, object? value) => SetGlobal(name, value);

    public T? GetGlobal<T>(string name) where T : class
    {
        if (_disposed) return null;
        try
        {
            var value = _engine.GetValue(name);
            if (value is ObjectWrapper ow && ow.Target is T typed)
                return typed;
            var clr = FromJsValue(value);
            if (clr is T fromValue)
                return fromValue;
        }
        catch
        {
        }
        if (_hostGlobals.TryGetValue(name, out var host) && host is T hostTyped)
            return hostTyped;
        return null;
    }

    public int StoreCallback(object callback)
    {
        var id = AllocCbId();
        if (_disposed || callback == null) return id;
        try
        {
            StoreInCallbackMap(id, ToJsValue(callback));
        }
        catch
        {
            try { _engine.Execute($"__g_cbs[{id}] = function(){{}};"); } catch { }
        }
        return id;
    }

    public void InvokeCallback(int id)
    {
        if (_disposed) return;
        try { _engine.Execute($"__g_invoke({id})"); } catch { }
    }

    public void InvokeCallbackWith(int id, object? arg)
    {
        if (_disposed) return;
        var tmp = $"__g_cbarg_{id}";
        try
        {
            if (arg == null)
            {
                _engine.Execute($"__g_invoke({id})");
                return;
            }

            // Host objects (ScriptEvent, ElementHost, ...) must stay wrapped so JS
            // keeps access to their methods; primitives go through JSON.
            if (!(arg is string || arg.GetType().IsPrimitive || arg is decimal))
            {
                _engine.SetValue(tmp, ToJsValue(arg));
                _engine.Execute($"__g_invoke({id}, {tmp}); delete {tmp};");
                return;
            }

            var node = JsonAotHelper.ToJsonNode(arg);
            if (node != null)
                _engine.Execute($"__g_invoke({id}, JSON.parse('{EscapeJs(node.ToJsonString())}'))");
        }
        catch
        {
            try { _engine.Execute($"delete {tmp};"); } catch { }
        }
    }

    public void RemoveCallback(int id)
    {
        if (_disposed) return;
        try { _engine.Execute($"__g_remove({id})"); } catch { }
    }

    public int CaptureFunction(string globalName)
    {
        var id = AllocCbId();
        if (_disposed) return id;
        try
        {
            var fn = _engine.GetValue(globalName);
            if (fn.Type == Types.Undefined)
                _engine.Execute($"__g_cbs[{id}] = {globalName};");
            else
                StoreInCallbackMap(id, fn);
        }
        catch { }
        return id;
    }

    public void ClearCallbacks()
    {
        if (_disposed) return;
        try { _engine.Execute("__g_cbs = {}; __g_cbid = 0;"); } catch { }
        _hostGlobals.Clear();
    }

    public void Reset()
    {
        if (_disposed) return;
        try
        {
            ClearCallbacks();
            _engine.Execute("for (var k in this) { if (typeof this[k] != 'function') delete this[k]; }");
        }
        catch { }
    }

    private GlobalSnapshot? _realmSnapshot;
    private bool _realmPristine;

    /// <summary>The post-bootstrap global surface, captured once so a navigation can return to
    /// it by rewriting the global property tables instead of re-interpreting the 1.2 MB script.
    /// The snapshot pins the bootstrap object graph (the prototype levels above all), which is
    /// exactly the state every later document starts from.</summary>
    public void CaptureRealmSnapshot()
    {
        if (_disposed) return;
        try
        {
            _realmSnapshot = _engine.Advanced.CaptureGlobalSnapshot();
            _realmPristine = true;
        }
        catch { _realmSnapshot = null; }
    }

    public bool TryRestoreRealm()
    {
        if (_disposed || _realmSnapshot == null) return false;
        try
        {
            _engine.Advanced.RestoreGlobalSnapshot(_realmSnapshot);
            if (_realmPristine)
            {
                _realmPristine = false;
                return true;
            }
            // The snapshot reverts the global bindings, not the object graphs behind them: a page
            // that wrote on Element.prototype or deleted one of its accessors left that mark on
            // the very level object the restore hands back. The bootstrap tail captured every
            // level's descriptors for exactly this repair; a refusal (a non-configurable property
            // the page planted) answers 0 and the caller re-bootstraps the long way.
            var repaired = _engine.Evaluate("typeof __acruxRepairRealm === 'function' ? __acruxRepairRealm() : 0");
            return repaired.IsNumber() && repaired.AsNumber() == 1;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _engine.Dispose();
        GC.SuppressFinalize(this);
    }

    private void StoreInCallbackMap(int id, JsValue value)
    {
        var tmp = $"__g_tmp_{id}";
        _engine.SetValue(tmp, value);
        _engine.Execute($"__g_cbs[{id}] = {tmp}; delete {tmp};");
    }

    private JsValue ToJsValue(object value)
    {
        if (value is JsValue js) return js;
        return JsValue.FromObject(_engine, value);
    }

    private static object? FromJsValue(JsValue value)
    {
        if (value == null) return null;
        switch (value.Type)
        {
            case Types.Undefined:
            case Types.Null:
                return null;
            case Types.String:
                return value.AsString();
            case Types.Boolean:
                return value.AsBoolean();
            case Types.Number:
                return value.AsNumber();
            default:
                return value.ToObject();
        }
    }

    private int AllocCbId()
    {
        lock (_cbLock) return _nextCbId++;
    }

    private static string EscapeJs(string s)
    {
        return s.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\n", "\\n").Replace("\r", "\\r");
    }
}
#endif
