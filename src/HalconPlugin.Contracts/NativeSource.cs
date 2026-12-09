using System.Xml.Linq;

namespace HalconPlugin;

/// <summary>Native file serialization only; algorithm selection remains with the agent.</summary>
public static class NativeSource
{
    public static string Build(string engine, string body)
    {
        if (engine == "hscript") return body;
        if (engine != "hdev") throw new PluginException("engine_unsupported", "Choose hdev or hscript.");
        return new XDocument(new XDeclaration("1.0", "utf-8", null),
            new XElement("hdevelop", new XAttribute("file_version", "1.2"), new XAttribute("halcon_version", "26.11.1.0"),
                new XElement("procedure", new XAttribute("name", "main"), new XElement("interface"),
                    new XElement("body", body.Replace("\r\n", "\n").Split('\n').Select(line =>
                        new XElement(string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('*') ? "c" : "l", line))),
                    new XElement("docu", new XAttribute("id", "main"), new XElement("parameters"))))).ToString();
    }
}
