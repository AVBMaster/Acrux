using Acrux.Core.Dom.Parser;
using Acrux.Core.JavaScript;

internal static class DomPrototypeSmoke
{
    public static int Run()
    {
        using var js = new JavaScriptEngine();
        var first = HtmlDocumentParserIntegration.ParseHtml(
            "<!doctype html><html><body><div id='first'><span>one</span><span>two</span></div></body></html>");
        js.LoadDocument(first);
        js.Execute("window.__firstProto = [document.body instanceof Element, " +
            "document.getElementById('first') instanceof Element, " +
            "document.body.children[0].children[0] instanceof Element];");
        bool firstOk = js.Evaluate("__firstProto.every(Boolean)") is true;

        js.Execute("Element.prototype.__perfPollution = 1;");
        var second = HtmlDocumentParserIntegration.ParseHtml(
            "<!doctype html><html><body><div id='second'><span>three</span></div></body></html>");
        js.LoadDocument(second);
        js.Execute("window.__secondProto = [document.body instanceof Element, " +
            "document.getElementById('second') instanceof Element, " +
            "document.body.children[0].children[0] instanceof Element, " +
            "!('__perfPollution' in Element)];");
        bool secondOk = js.Evaluate("__secondProto.every(Boolean)") is true;
        Console.WriteLine($"[domproto] first={firstOk} second={secondOk}");
        return firstOk && secondOk ? 0 : 1;
    }
}
