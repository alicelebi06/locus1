namespace Locus.Models
{
    /// <summary>İlan fotoğrafı. Dosya App_Data/uploads/properties/{PropertyId}/{FileName} yolunda, /uploads altından sunulur.</summary>
    public class PropertyPhoto
    {
        public int PhotoId { get; set; }
        public int PropertyId { get; set; }
        public string FileName { get; set; } = string.Empty;
        /// <summary>Oda etiketi: Salon, Yatak Odası, Mutfak, Banyo, Tuvalet (WC) … (bkz. <see cref="PropertyOptions.PhotoRoomTypes"/>).</summary>
        public string RoomType { get; set; } = "Diğer";
        public string? Caption { get; set; }
        public bool IsCover { get; set; }
        public int SortOrder { get; set; }

        public string Url => $"/uploads/properties/{PropertyId}/{FileName}";
    }
}
