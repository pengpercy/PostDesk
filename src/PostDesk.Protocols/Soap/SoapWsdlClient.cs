using System.Xml.Linq;
using PostDesk.Core.Models;

namespace PostDesk.Protocols.Soap;

public sealed record SoapOperationTemplate(string Name, string EndpointUrl, string SoapAction, string EnvelopeXml);

/// <summary>
/// 零反射 WSDL 1.1 解析与 SOAP 1.1 / 1.2 Envelope 构造器（兼容 NativeAOT）。
/// </summary>
public static class SoapWsdlClient
{
    public static List<SoapOperationTemplate> ParseWsdl(string wsdlXml)
    {
        var doc = XDocument.Parse(wsdlXml);
        var root = doc.Root ?? throw new FormatException("Empty WSDL document.");
        var targetNs = root.Attribute("targetNamespace")?.Value ?? "http://tempuri.org/";

        var endpoint = root.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "address" && e.Attribute("location") is not null)
            ?.Attribute("location")?.Value ?? string.Empty;

        var actionsByOp = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var bindingOp in root.Descendants().Where(e => e.Name.LocalName == "operation" && e.Parent?.Name.LocalName == "binding"))
        {
            var opName = bindingOp.Attribute("name")?.Value;
            var soapAction = bindingOp.Elements().FirstOrDefault(e => e.Name.LocalName == "operation")?.Attribute("soapAction")?.Value;
            if (!string.IsNullOrEmpty(opName) && soapAction is not null)
                actionsByOp[opName] = soapAction;
        }

        var ops = new List<SoapOperationTemplate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var portOp in root.Descendants().Where(e => e.Name.LocalName == "operation" && e.Parent?.Name.LocalName == "portType"))
        {
            var name = portOp.Attribute("name")?.Value;
            if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
            var action = actionsByOp.TryGetValue(name, out var a) ? a : $"{targetNs.TrimEnd('/')}/{name}";
            var envelope = BuildEnvelope(targetNs, name);
            ops.Add(new SoapOperationTemplate(name, endpoint, action, envelope));
        }

        return ops;
    }

    public static string BuildEnvelope(string targetNamespace, string operationName, bool soap12 = false)
    {
        var envNs = soap12 ? "http://www.w3.org/2003/05/soap-envelope" : "http://schemas.xmlsoap.org/soap/envelope/";
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <soap:Envelope xmlns:soap="{envNs}" xmlns:tns="{targetNamespace}">
              <soap:Header/>
              <soap:Body>
                <tns:{operationName}>
                </tns:{operationName}>
              </soap:Body>
            </soap:Envelope>
            """;
    }

    public static RequestDefinition ToRequestDefinition(SoapOperationTemplate op, bool soap12 = false) => new()
    {
        Protocol = RequestProtocol.Soap,
        Name = op.Name,
        Method = "POST",
        Url = op.EndpointUrl,
        Headers =
        [
            new KeyValueItem { Key = "Content-Type", Value = soap12 ? "application/soap+xml; charset=utf-8" : "text/xml; charset=utf-8" },
            new KeyValueItem { Key = "SOAPAction", Value = $"\"{op.SoapAction}\"" }
        ],
        Body = new RequestBodyConfig
        {
            Mode = BodyMode.Raw,
            RawLanguage = RawBodyLanguage.Xml,
            Raw = op.EnvelopeXml
        }
    };
}
