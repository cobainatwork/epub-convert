using System.Xml.Linq;

namespace EpubVerticalConverter.Core.Epub;

/// <summary>EPUB 容器與 OPF 用到的 XML 命名空間。</summary>
internal static class EpubNamespaces
{
    public static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";
    public static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    public static readonly XNamespace Container = "urn:oasis:names:tc:opendocument:xmlns:container";
}
