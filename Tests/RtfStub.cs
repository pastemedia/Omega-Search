// The Linux checks exercise PDF, DOCX and XLSX only.
namespace System.Windows.Forms;
enum RichTextBoxStreamType { RichText }
sealed class RichTextBox : IDisposable {
    public string Text=>throw new PlatformNotSupportedException();
    public void LoadFile(Stream stream,RichTextBoxStreamType type)=>throw new PlatformNotSupportedException();
    public void Dispose(){}
}
