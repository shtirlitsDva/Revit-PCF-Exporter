using System.Text;

using PcfExporter.Configuration;

namespace PcfExporter.Output
{
    /// <summary>Writes a composed PCF document to disk.</summary>
    public interface IOutputWriter
    {
        void Write(string fullPath, StringBuilder content, OutputEncodingChoice encoding);
    }

    public sealed class FileOutputWriter : IOutputWriter
    {
#if NETFRAMEWORK
        private static readonly Encoding Windows1252 = Encoding.GetEncoding(1252);
#else
        private static readonly Encoding Windows1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252);
#endif

        public void Write(string fullPath, StringBuilder content, OutputEncodingChoice encoding)
        {
            Encoding enc = encoding == OutputEncodingChoice.Utf8Bom
                ? Encoding.UTF8
                : Windows1252;

            using (var w = new System.IO.StreamWriter(fullPath, false, enc))
            {
                w.Write(content.ToString());
            }
        }
    }
}
