/* ============================================================
   LocusDb.sql  -  Locus Akıllı Emlak Platformu (Proje #3)
   Tablolar, kısıtlar, stored procedure, ilan no dizisi ve örnek veri.
   SSMS'te tek seferde (F5) çalıştırılabilir. Yeniden çalıştırılabilir.
   Gereksinim: SQL Server 2016 SP1 veya üzeri
   Demo hesaplar (şifre: Locus123!) — tek hesap tipi: herkes ev arayabilir ve ilan verebilir.
     İlanı olanlar : mehmet.yilmaz@locus.test, ayse.demir@locus.test, can.kaya@locus.test, zeynep.arslan@locus.test
     Ev arayanlar  : deniz.ozturk@locus.test, ece.sahin@locus.test, burak.aydin@locus.test, selin.koc@locus.test, emre.celik@locus.test
   ============================================================ */

USE master;
GO

IF DB_ID(N'LocusDb') IS NULL
    CREATE DATABASE LocusDb;
GO

-- SQL Express'te varsayılan olarak açık olan AUTO_CLOSE, boşta kalan veritabanını kapatır;
-- sonraki ilk istek yavaşlar ve "arada bir" bağlantı zaman aşımı görülür. Kapatıyoruz.
ALTER DATABASE LocusDb SET AUTO_CLOSE OFF;
GO

USE LocusDb;
GO

-- Filtrelenmiş dizin (tek kapak fotoğrafı) için gerekli oturum ayarları (sqlcmd varsayılanı kapalıdır)
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

/* ---------- Temizlik (yeniden çalıştırma için; FK sırasına dikkat) ---------- */
DROP PROCEDURE IF EXISTS dbo.sp_FilterProperties;
DROP TABLE IF EXISTS dbo.Favorites;
DROP TABLE IF EXISTS dbo.PropertyReviews;
DROP TABLE IF EXISTS dbo.PropertyPhotos;
DROP TABLE IF EXISTS dbo.Properties;
DROP TABLE IF EXISTS dbo.Users;
DROP SEQUENCE IF EXISTS dbo.ListingNumberSeq;
GO

/* ---------- İlan No dizisi (Sahibinden tarzı 10 haneli, benzersiz) ---------- */
CREATE SEQUENCE dbo.ListingNumberSeq AS BIGINT START WITH 1026001001 INCREMENT BY 1;
GO

/* ---------- Tablolar ---------- */
CREATE TABLE Users (
    UserId INT PRIMARY KEY IDENTITY(1,1),
    FullName NVARCHAR(100) NOT NULL,
    Email NVARCHAR(100) NOT NULL CONSTRAINT UQ_Users_Email UNIQUE,
    PhoneNumber NVARCHAR(20) NULL,
    PasswordHash NVARCHAR(255) NOT NULL,
    EmailConfirmed BIT NOT NULL CONSTRAINT DF_Users_EmailConfirmed DEFAULT 0,
    EmailConfirmationToken NVARCHAR(100) NULL,
    TargetLocation NVARCHAR(200) NULL,   -- Hedef adı (kampüs, iş yeri ya da haritadan aranan yer)
    TargetLat FLOAT NULL,
    TargetLng FLOAT NULL,
    QuizAnswersJson NVARCHAR(MAX) NULL CONSTRAINT CK_Users_QuizJson CHECK (QuizAnswersJson IS NULL OR ISJSON(QuizAnswersJson) = 1),
    CreatedAt DATETIME NOT NULL CONSTRAINT DF_Users_CreatedAt DEFAULT GETDATE()
    -- Tek hesap tipi: her kullanıcı hem ev arayabilir hem ilan verebilir.
    -- İlan verirken iletişim telefonu zorunludur (uygulama katmanında kontrol edilir).
);
GO

CREATE TABLE Properties (
    PropertyId INT PRIMARY KEY IDENTITY(1,1),
    ListingNumber BIGINT NOT NULL CONSTRAINT DF_Properties_ListingNumber DEFAULT (NEXT VALUE FOR dbo.ListingNumberSeq)
        CONSTRAINT UQ_Properties_ListingNumber UNIQUE,
    LandlordId INT NOT NULL CONSTRAINT FK_Properties_Users FOREIGN KEY REFERENCES Users(UserId),
    Title NVARCHAR(150) NOT NULL,
    Description NVARCHAR(MAX) NOT NULL,
    Address NVARCHAR(250) NULL,
    District NVARCHAR(40) NOT NULL CONSTRAINT DF_Properties_District DEFAULT N'',   -- İlçe (Sahibinden tarzı ilçe araması)
    Neighborhood NVARCHAR(80) NULL,                                                 -- Mahalle / semt
    RentPrice DECIMAL(18,2) NOT NULL,
    Deposit DECIMAL(18,2) NOT NULL DEFAULT 0,
    Dues DECIMAL(18,2) NOT NULL DEFAULT 0,
    EstimatedUtilities DECIMAL(18,2) NOT NULL DEFAULT 1500,
    -- Genel metrikler
    RoomCount NVARCHAR(10) NOT NULL,
    GrossSquareMeters INT NOT NULL,
    NetSquareMeters INT NOT NULL,
    BuildingAge NVARCHAR(10) NOT NULL CHECK (BuildingAge IN ('0', '1-5', '6-10', '11-15', '16+')),
    TotalFloors INT NOT NULL CHECK (TotalFloors >= 1),
    FloorNumber INT NOT NULL CHECK (FloorNumber >= 0),   -- 0 = Giriş / Bahçe katı
    -- Teknik özellikler
    HeatingType NVARCHAR(30) NOT NULL,
    BathroomCount INT NOT NULL DEFAULT 1,
    ToiletCount INT NOT NULL DEFAULT 1 CHECK (ToiletCount BETWEEN 0 AND 6),        -- Ayrı WC sayısı
    KitchenType NVARCHAR(10) NOT NULL DEFAULT N'Kapalı' CHECK (KitchenType IN (N'Açık', N'Kapalı')),
    HasBalcony BIT NOT NULL DEFAULT 0,
    HasElevator BIT NOT NULL DEFAULT 0,
    ParkingType NVARCHAR(20) NOT NULL DEFAULT N'Yok' CHECK (ParkingType IN (N'Açık Otopark', N'Kapalı Otopark', N'Yok')),
    -- Durum
    IsFurnished BIT NOT NULL DEFAULT 0,
    HasFiberInternet BIT NOT NULL DEFAULT 0,
    UsageStatus NVARCHAR(30) NOT NULL DEFAULT N'Boş',
    IsInComplex BIT NOT NULL DEFAULT 0,
    ComplexName NVARCHAR(100) NULL,
    EnergyRating NCHAR(1) NULL CHECK (EnergyRating IN ('A', 'B', 'C', 'D', 'E', 'F', 'G')),
    DeedStatus NVARCHAR(30) NULL,
    IsSubletAllowed BIT NOT NULL DEFAULT 0,
    -- Konum & yaşam tarzı
    Latitude FLOAT NOT NULL,
    Longitude FLOAT NOT NULL,
    Facade NVARCHAR(20) NOT NULL DEFAULT 'South',
    QuietScore INT CHECK (QuietScore BETWEEN 1 AND 10),
    SocialScore INT CHECK (SocialScore BETWEEN 1 AND 10),
    TransitScore INT CHECK (TransitScore BETWEEN 1 AND 10),
    ImageUrl NVARCHAR(500),
    IsActive BIT NOT NULL DEFAULT 1,
    CreatedAt DATETIME NOT NULL DEFAULT GETDATE(),
    CONSTRAINT CK_Properties_M2 CHECK (NetSquareMeters <= GrossSquareMeters),
    CONSTRAINT CK_Properties_Floor CHECK (FloorNumber <= TotalFloors)
);
GO

CREATE INDEX IX_Properties_Landlord ON Properties(LandlordId);
CREATE INDEX IX_Properties_District ON Properties(District);
GO

/* İlan fotoğrafları: oda etiketi (Salon, Yatak Odası, Mutfak, Banyo, Tuvalet …), kapak ve sıra.
   Dosyalar sunucuda App_Data/uploads/properties/{PropertyId}/ altında saklanır; burada yalnızca dosya adı tutulur. */
CREATE TABLE PropertyPhotos (
    PhotoId INT PRIMARY KEY IDENTITY(1,1),
    PropertyId INT NOT NULL CONSTRAINT FK_Photos_Properties FOREIGN KEY REFERENCES Properties(PropertyId) ON DELETE CASCADE,
    FileName NVARCHAR(200) NOT NULL,
    RoomType NVARCHAR(30) NOT NULL CONSTRAINT DF_Photos_RoomType DEFAULT N'Diğer',
    Caption NVARCHAR(100) NULL,
    IsCover BIT NOT NULL CONSTRAINT DF_Photos_IsCover DEFAULT 0,
    SortOrder INT NOT NULL CONSTRAINT DF_Photos_Sort DEFAULT 0,
    CreatedAt DATETIME NOT NULL CONSTRAINT DF_Photos_CreatedAt DEFAULT GETDATE()
);
GO

CREATE INDEX IX_Photos_Property ON PropertyPhotos(PropertyId, SortOrder);
-- Bir ilanın en fazla bir kapak fotoğrafı olabilir.
CREATE UNIQUE INDEX UX_Photos_Cover ON PropertyPhotos(PropertyId) WHERE IsCover = 1;
GO

CREATE TABLE PropertyReviews (
    ReviewId INT PRIMARY KEY IDENTITY(1,1),
    PropertyId INT NOT NULL CONSTRAINT FK_Reviews_Properties FOREIGN KEY REFERENCES Properties(PropertyId),
    UserId INT NOT NULL CONSTRAINT FK_Reviews_Users FOREIGN KEY REFERENCES Users(UserId),
    LandlordId INT NOT NULL CONSTRAINT FK_Reviews_Landlord FOREIGN KEY REFERENCES Users(UserId),
    Rating TINYINT NOT NULL CHECK (Rating BETWEEN 1 AND 5),
    HeatingRating TINYINT NOT NULL CHECK (HeatingRating BETWEEN 1 AND 5),
    LandlordRating TINYINT NOT NULL CHECK (LandlordRating BETWEEN 1 AND 5),
    CleanlinessRating TINYINT NOT NULL CHECK (CleanlinessRating BETWEEN 1 AND 5),
    Comment NVARCHAR(1000) NOT NULL CONSTRAINT DF_Reviews_Comment DEFAULT N'',   -- Ev hakkında yorum (alt sınır yok)
    LandlordComment NVARCHAR(1000) NULL,   -- Ev sahibi hakkında görüş (isteğe bağlı); ev sahibinin profilinde listelenir
    CreatedAt DATETIME NOT NULL DEFAULT GETDATE(),
    CONSTRAINT UQ_Reviews_UserProperty UNIQUE (UserId, PropertyId)   -- kiracı başına ilan başına tek yorum
);
GO

CREATE INDEX IX_Reviews_Landlord ON PropertyReviews(LandlordId);
GO

CREATE TABLE Favorites (
    UserId INT NOT NULL CONSTRAINT FK_Favorites_Users FOREIGN KEY REFERENCES Users(UserId) ON DELETE CASCADE,
    PropertyId INT NOT NULL CONSTRAINT FK_Favorites_Properties FOREIGN KEY REFERENCES Properties(PropertyId) ON DELETE CASCADE,
    CreatedAt DATETIME NOT NULL DEFAULT GETDATE(),
    CONSTRAINT PK_Favorites PRIMARY KEY (UserId, PropertyId)
);
GO

/* ---------- Stored Procedure ---------- */
CREATE PROCEDURE sp_FilterProperties
    @MaxPrice DECIMAL(18,2) = NULL,
    @RoomCount NVARCHAR(10) = NULL,
    @District NVARCHAR(40) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SELECT p.*, u.FullName AS LandlordName
    FROM Properties p
    INNER JOIN Users u ON p.LandlordId = u.UserId
    WHERE p.IsActive = 1
      AND (@MaxPrice IS NULL OR p.RentPrice <= @MaxPrice)
      AND (@RoomCount IS NULL OR p.RoomCount = @RoomCount)
      AND (@District IS NULL OR p.District = @District);
END;
GO

/* ---------- Seed: Kullanıcılar ----------
   Tüm demo kullanıcıların şifresi: Locus123!  (ASP.NET Core PasswordHasher V3 hash'i) */
INSERT INTO Users (FullName, Email, PhoneNumber, PasswordHash, EmailConfirmed, TargetLocation, TargetLat, TargetLng, QuizAnswersJson, CreatedAt)
VALUES
(N'Mehmet Yılmaz', N'mehmet.yilmaz@locus.test', N'0532 418 27 63', N'AQAAAAIAAYagAAAAEP1MiwHgVF5PaNFOXcI58P60TKZ873XVL9Oz0pI9cxwSN0XbXpIT+d+sSo/TYPxBnA==', 1, NULL, NULL, NULL, NULL, '2023-03-14'),
(N'Ayşe Demir', N'ayse.demir@locus.test', N'0533 702 15 48', N'AQAAAAIAAYagAAAAEP1MiwHgVF5PaNFOXcI58P60TKZ873XVL9Oz0pI9cxwSN0XbXpIT+d+sSo/TYPxBnA==', 1, NULL, NULL, NULL, NULL, '2023-09-02'),
(N'Can Kaya', N'can.kaya@locus.test', N'0542 316 90 21', N'AQAAAAIAAYagAAAAEP1MiwHgVF5PaNFOXcI58P60TKZ873XVL9Oz0pI9cxwSN0XbXpIT+d+sSo/TYPxBnA==', 1, NULL, NULL, NULL, NULL, '2024-01-22'),
(N'Zeynep Arslan', N'zeynep.arslan@locus.test', N'0505 287 64 39', N'AQAAAAIAAYagAAAAEP1MiwHgVF5PaNFOXcI58P60TKZ873XVL9Oz0pI9cxwSN0XbXpIT+d+sSo/TYPxBnA==', 1, NULL, NULL, NULL, NULL, '2024-06-10'),
(N'Deniz Öztürk', N'deniz.ozturk@locus.test', N'0536 551 08 72', N'AQAAAAIAAYagAAAAEP1MiwHgVF5PaNFOXcI58P60TKZ873XVL9Oz0pI9cxwSN0XbXpIT+d+sSo/TYPxBnA==', 1, N'itu-ayazaga', 41.1055, 29.0225, N'{"TargetKey":"itu-ayazaga","TransportMode":"Transit","Lifestyle":"Quiet","Schedule":"NightOwl","LightSensitivity":"High"}', '2025-08-30'),
(N'Ece Şahin', N'ece.sahin@locus.test', NULL, N'AQAAAAIAAYagAAAAEP1MiwHgVF5PaNFOXcI58P60TKZ873XVL9Oz0pI9cxwSN0XbXpIT+d+sSo/TYPxBnA==', 1, N'marmara-goztepe', 40.9875, 29.0575, N'{"TargetKey":"marmara-goztepe","TransportMode":"Walk","Lifestyle":"Social","Schedule":"NightOwl","LightSensitivity":"Medium"}', '2024-09-12'),
(N'Burak Aydın', N'burak.aydin@locus.test', NULL, N'AQAAAAIAAYagAAAAEP1MiwHgVF5PaNFOXcI58P60TKZ873XVL9Oz0pI9cxwSN0XbXpIT+d+sSo/TYPxBnA==', 1, N'isik-maslak', 41.1085, 29.0205, N'{"TargetKey":"isik-maslak","TransportMode":"Car","Lifestyle":"Shelter","Schedule":"EarlyBird","LightSensitivity":"Medium"}', '2024-02-05'),
(N'Selin Koç', N'selin.koc@locus.test', NULL, N'AQAAAAIAAYagAAAAEP1MiwHgVF5PaNFOXcI58P60TKZ873XVL9Oz0pI9cxwSN0XbXpIT+d+sSo/TYPxBnA==', 1, N'bogazici-guney', 41.0833, 29.0503, N'{"TargetKey":"bogazici-guney","TransportMode":"Transit","Lifestyle":"Social","Schedule":"EarlyBird","LightSensitivity":"High"}', '2024-10-01'),
(N'Emre Çelik', N'emre.celik@locus.test', NULL, N'AQAAAAIAAYagAAAAEP1MiwHgVF5PaNFOXcI58P60TKZ873XVL9Oz0pI9cxwSN0XbXpIT+d+sSo/TYPxBnA==', 1, N'isik-sile', 41.17, 29.564, N'{"TargetKey":"isik-sile","TransportMode":"Car","Lifestyle":"Quiet","Schedule":"EarlyBird","LightSensitivity":"High"}', '2023-11-18');
GO

/* ---------- Seed: İlanlar ----------
   Tahmini fatura kuralı (m²'ye göre otomatik):
   <=40 m² : 1000 TL | 41-70 m² : 1500 TL | 71-100 m² : 1900 TL | >100 m² : 2400 TL
   ListingNumber, dbo.ListingNumberSeq dizisinden otomatik atanır. */
DECLARE @L1 INT = (SELECT UserId FROM Users WHERE Email = N'mehmet.yilmaz@locus.test');
DECLARE @L2 INT = (SELECT UserId FROM Users WHERE Email = N'ayse.demir@locus.test');
DECLARE @L3 INT = (SELECT UserId FROM Users WHERE Email = N'can.kaya@locus.test');
DECLARE @L4 INT = (SELECT UserId FROM Users WHERE Email = N'zeynep.arslan@locus.test');

INSERT INTO Properties
(LandlordId, Title, Description, Address, RentPrice, Deposit, Dues, EstimatedUtilities, RoomCount,
 GrossSquareMeters, NetSquareMeters, Latitude, Longitude, Facade, QuietScore, SocialScore, TransitScore, ImageUrl,
 BuildingAge, TotalFloors, FloorNumber, HeatingType, BathroomCount, KitchenType, HasBalcony, HasElevator, ParkingType,
 IsFurnished, HasFiberInternet, UsageStatus, IsInComplex, ComplexName, EnergyRating, DeedStatus, IsSubletAllowed, IsActive, CreatedAt)
VALUES
(@L1, N'Şile Merkez''de Deniz Esintili 1+1',
 N'Şile çarşıya 5 dakika yürüme mesafesinde, yeni boyanmış, eşyasız 1+1 daire. Doğalgaz kombili, sakin bir sokakta. Depozito bir kira bedelidir.',
 N'Hacı Kasım Mah., Şile / İstanbul', 9500, 9500, 400, 1500, N'1+1',
 55, 45, 41.1760, 29.6130, N'South', 9, 4, 3, N'/images/properties/sile-merkez-1.jpg',
 N'11-15', 3, 2, N'Kombi (Doğalgaz)', 1, N'Kapalı', 1, 0, N'Yok',
 0, 0, N'Boş', 0, NULL, N'D', N'Kat Mülkiyeti', 0, 1, '2026-09-02'),

(@L2, N'Ocaklı''da Bahçeli Sakin 2+1',
 N'Ormanla iç içe, geniş bahçeli müstakil katı. Yazlık-kışlık kullanıma uygun, otopark mevcut. Toplu taşıma sınırlıdır, araç önerilir.',
 N'Ocaklı Köyü, Şile / İstanbul', 14000, 14000, 0, 1900, N'2+1',
 110, 95, 41.1690, 29.6240, N'East', 10, 2, 2, N'/images/properties/sile-ocakli-2.jpg',
 N'6-10', 2, 0, N'Soba', 1, N'Kapalı', 1, 0, N'Açık Otopark',
 0, 0, N'Boş', 0, NULL, N'E', N'Müstakil Tapulu', 0, 1, '2026-09-05'),

(@L3, N'Ağva Sahile Yakın Doğa Evi 1+1',
 N'Ağva''da denize yürüyüş mesafesinde, huzurlu ve manzaralı bir daire. Hemen taşınmaya uygun. Evcil hayvan konusunda ev sahibiyle görüşülür.',
 N'Ağva Mah., Şile / İstanbul', 11000, 0, 0, 1500, N'1+1',
 65, 55, 41.1370, 29.8570, N'South', 10, 3, 1, N'/images/properties/sile-agva-3.jpg',
 N'1-5', 3, 1, N'Klima', 1, N'Açık', 1, 0, N'Açık Otopark',
 0, 0, N'Boş', 1, N'Ağva Doğa Evleri', N'B', N'Kat İrtifakı', 1, 1, '2026-09-08'),

(@L1, N'Şile MYO Yakını Öğrenci Stüdyosu',
 N'Meslek yüksekokuluna yürüme mesafesinde, eşyalı stüdyo. Aidat internet ve su dahildir. Öğrencilere uygun, sessiz bina.',
 N'Kumbaba Mah., Şile / İstanbul', 7500, 7500, 250, 1000, N'1+0',
 35, 30, 41.1800, 29.6100, N'West', 8, 5, 3, N'/images/properties/sile-myo-4.jpg',
 N'6-10', 4, 3, N'Kombi (Doğalgaz)', 1, N'Açık', 0, 0, N'Yok',
 1, 1, N'Boş', 0, NULL, N'C', N'Kat Mülkiyeti', 1, 1, '2026-09-10'),

(@L2, N'Maslak Plaza Çevresinde Modern 1+1',
 N'Maslak iş merkezlerine yürüme mesafesinde, güvenlikli site içinde 1+1. Kapalı otopark, spor salonu ve 7/24 güvenlik. Metroya 7 dakika.',
 N'Maslak Mah., Sarıyer / İstanbul', 38000, 38000, 1500, 1500, N'1+1',
 70, 55, 41.1090, 29.0205, N'North', 6, 7, 9, N'/images/properties/maslak-plaza-5.jpg',
 N'1-5', 22, 14, N'Merkezi (Pay Ölçer)', 1, N'Açık', 0, 1, N'Kapalı Otopark',
 0, 1, N'Boş', 1, N'Maslak Vadi Evleri', N'A', N'Kat Mülkiyeti', 0, 1, '2026-09-12'),

(@L3, N'Ayazağa Rezidans 2+1 Geniş Daire',
 N'Metro hattına çok yakın, rezidans konseptli 2+1. Yüksek kat, açık mutfak, eşyalı. Kiracıdan 2 kira depozito alınır.',
 N'Ayazağa Mah., Sarıyer / İstanbul', 55000, 110000, 2800, 1900, N'2+1',
 110, 90, 41.1040, 29.0230, N'South', 5, 7, 9, N'/images/properties/ayazaga-rezidans-6.jpg',
 N'1-5', 18, 12, N'Merkezi (Pay Ölçer)', 2, N'Açık', 1, 1, N'Kapalı Otopark',
 1, 1, N'Boş', 1, N'Ayazağa Rezidans', N'A', N'Kat Mülkiyeti', 0, 1, '2026-09-14'),

(@L4, N'İTÜ Ayazağa Kampüsüne Yürüme Mesafesi Stüdyo',
 N'Kampüse 8 dakika yürüyüş. Çalışma masalı, hızlı fiber internetli, öğrenci dostu stüdyo. Sessiz saatler bina yönetimince uygulanır.',
 N'Reşitpaşa Mah., Sarıyer / İstanbul', 26000, 26000, 900, 1000, N'1+0',
 42, 35, 41.1065, 29.0245, N'East', 7, 6, 8, N'/images/properties/itu-studyo-7.jpg',
 N'6-10', 5, 2, N'Kombi (Doğalgaz)', 1, N'Açık', 0, 1, N'Yok',
 1, 1, N'Boş', 0, NULL, N'C', N'Kat Mülkiyeti', 1, 1, '2026-09-15'),

(@L1, N'Barbaros Bulvarı''nda Merkezi 2+1',
 N'Beşiktaş çarşıya ve vapur iskelesine yürüme mesafesinde, ferah ve bakımlı 2+1. Bina asansörlü. Cadde tarafı gece hareketli olabilir.',
 N'Sinanpaşa Mah., Beşiktaş / İstanbul', 52000, 52000, 2200, 1900, N'2+1',
 100, 85, 41.0435, 29.0090, N'West', 4, 9, 10, N'/images/properties/besiktas-barbaros-8.jpg',
 N'16+', 6, 4, N'Kombi (Doğalgaz)', 1, N'Kapalı', 1, 1, N'Yok',
 0, 1, N'Kiracılı', 0, NULL, N'D', N'Kat Mülkiyeti', 0, 1, '2026-09-17'),

(@L2, N'Ortaköy Boğaz Esintili 1+1',
 N'Ortaköy meydanına 3 dakika, Boğaz manzaralı balkonlu 1+1. Kafe ve restoranların tam merkezinde. Hafta sonları dışarıdan gürültü gelebilir.',
 N'Ortaköy Mah., Beşiktaş / İstanbul', 42000, 42000, 1800, 1500, N'1+1',
 70, 60, 41.0480, 29.0265, N'East', 4, 10, 7, N'/images/properties/ortakoy-bogaz-9.jpg',
 N'16+', 4, 3, N'Kombi (Doğalgaz)', 1, N'Kapalı', 1, 0, N'Yok',
 1, 1, N'Boş', 0, NULL, N'E', N'Kat Mülkiyeti', 1, 1, '2026-09-19'),

(@L3, N'Levent''te Lüks Site İçinde 3+1',
 N'Levent iş merkezleri ve metroya yürüme mesafesinde, geniş aileler veya ev arkadaşları için 3+1. Sitede yüzme havuzu ve kapalı otopark mevcuttur.',
 N'Levent Mah., Beşiktaş / İstanbul', 95000, 190000, 6000, 2400, N'3+1',
 165, 140, 41.0790, 29.0110, N'South', 6, 8, 10, N'/images/properties/levent-site-10.jpg',
 N'6-10', 15, 9, N'Merkezi (Pay Ölçer)', 2, N'Kapalı', 1, 1, N'Kapalı Otopark',
 0, 1, N'Boş', 1, N'Levent Park Evleri', N'B', N'Kat Mülkiyeti', 0, 1, '2026-09-20'),

(@L4, N'Etiler Cadde Üstü Şık 2+1',
 N'Etiler''in kafe ve mağaza kültürünün merkezinde, yeni yenilenmiş 2+1. Kombi yeni, ısı yalıtımı yapılmıştır. Kiralık, evcil hayvan yasak.',
 N'Etiler Mah., Beşiktaş / İstanbul', 70000, 70000, 3500, 1900, N'2+1',
 115, 100, 41.0785, 29.0345, N'North', 5, 9, 7, N'/images/properties/etiler-cadde-11.jpg',
 N'11-15', 5, 2, N'Kombi (Doğalgaz)', 1, N'Açık', 1, 1, N'Açık Otopark',
 0, 1, N'Boş', 0, NULL, N'C', N'Kat Mülkiyeti', 0, 1, '2026-09-22'),

(@L1, N'Moda''da Sakin Sokakta Karakter Dolu 1+1',
 N'Moda sahiline 5 dakika, tarihi binada yüksek tavanlı, parkeli 1+1. Kitapçılar ve kafelerle çevrili. Binada asansör yoktur.',
 N'Caferağa Mah., Kadıköy / İstanbul', 35000, 35000, 600, 1500, N'1+1',
 60, 50, 40.9885, 29.0255, N'North', 8, 9, 7, N'/images/properties/kadikoy-moda-12.jpg',
 N'16+', 5, 5, N'Kombi (Doğalgaz)', 1, N'Kapalı', 1, 0, N'Yok',
 0, 0, N'Boş', 0, NULL, N'F', N'Kat Mülkiyeti', 0, 1, '2026-09-24'),

(@L2, N'Yeldeğirmeni''nde Sanatçı Ruhlu Stüdyo',
 N'Sanat galerileri ve kafelerle çevrili renkli bir mahallede, ferah stüdyo daire. Kadıköy iskelesine ve Marmaray''a yürüme mesafesi.',
 N'Rasimpaşa Mah., Kadıköy / İstanbul', 27000, 0, 300, 1000, N'1+0',
 45, 38, 40.9985, 29.0260, N'South', 6, 10, 8, N'/images/properties/kadikoy-yeldegirmeni-13.jpg',
 N'16+', 4, 1, N'Kombi (Doğalgaz)', 1, N'Açık', 0, 0, N'Yok',
 1, 1, N'Boş', 0, NULL, N'D', N'Kat Mülkiyeti', 1, 1, '2026-09-26'),

(@L3, N'Kozyatağı Metro Yanı Geniş 2+1',
 N'Kozyatağı metro istasyonuna 4 dakika, alışveriş merkezlerine yakın, güneş alan 2+1. Sitede çocuk parkı ve açık otopark var.',
 N'Kozyatağı Mah., Kadıköy / İstanbul', 45000, 45000, 2500, 1900, N'2+1',
 110, 95, 40.9770, 29.0950, N'East', 7, 6, 9, N'/images/properties/kozyatagi-metro-14.jpg',
 N'6-10', 12, 7, N'Merkezi (Pay Ölçer)', 2, N'Kapalı', 1, 1, N'Açık Otopark',
 0, 1, N'Kiracılı', 1, N'Kozyatağı Yaşam Sitesi', N'B', N'Kat Mülkiyeti', 0, 1, '2026-09-28'),

(@L4, N'Caddebostan Sahil Yakını Ferah 3+1',
 N'Bağdat Caddesi''ne ve sahile yürüme mesafesinde, geniş balkonlu ve gün ışığı bol 3+1. Kapalı otopark ve güvenlik mevcuttur.',
 N'Caddebostan Mah., Kadıköy / İstanbul', 75000, 150000, 3000, 2400, N'3+1',
 150, 130, 40.9655, 29.0605, N'South', 8, 8, 6, N'/images/properties/caddebostan-sahil-15.jpg',
 N'1-5', 8, 4, N'Yerden Isıtma', 2, N'Açık', 1, 1, N'Kapalı Otopark',
 0, 1, N'Boş', 0, NULL, N'A', N'Kat Mülkiyeti', 0, 1, '2026-09-30'),

(@L1, N'Altunizade Marmaray Yanı 1+1',
 N'Marmaray istasyonuna ve Capitol AVM''ye yürüme mesafesinde, yeni binada 1+1. Hem Anadolu hem Avrupa yakasına ulaşım kolay.',
 N'Altunizade Mah., Üsküdar / İstanbul', 33000, 33000, 1200, 1500, N'1+1',
 65, 55, 41.0225, 29.0420, N'West', 6, 7, 9, N'/images/properties/uskudar-altunizade-16.jpg',
 N'0', 10, 6, N'Kombi (Doğalgaz)', 1, N'Açık', 1, 1, N'Kapalı Otopark',
 0, 1, N'Boş', 1, N'Altunizade Konakları', N'A', N'Kat İrtifakı', 1, 1, '2026-10-02'),

(@L2, N'Kuzguncuk''ta Bahçe Manzaralı 2+1',
 N'Kuzguncuk''un huzurlu sokaklarında, bahçe manzaralı, ahşap detaylı 2+1. Sahile 3 dakika. Ulaşım için otobüs hatları mevcut, metro yok.',
 N'Kuzguncuk Mah., Üsküdar / İstanbul', 48000, 48000, 800, 1900, N'2+1',
 95, 80, 41.0370, 29.0280, N'East', 9, 8, 5, N'/images/properties/uskudar-kuzguncuk-17.jpg',
 N'16+', 3, 2, N'Kombi (Doğalgaz)', 1, N'Kapalı', 0, 0, N'Yok',
 0, 0, N'Mülk Sahibi Oturuyor', 0, NULL, N'E', N'Kat Mülkiyeti', 0, 1, '2026-10-04'),

(@L3, N'Çengelköy Sahil Hattı 2+1',
 N'Çengelköy iskelesine yakın, Boğaz''a nazır, balkonlu 2+1. Sakin ve aile dostu bir çevre. Çay bahçeleri ve kafeler yürüme mesafesinde.',
 N'Çengelköy Mah., Üsküdar / İstanbul', 40000, 40000, 1500, 1900, N'2+1',
 105, 90, 41.0555, 29.0625, N'North', 8, 7, 6, N'/images/properties/uskudar-cengelkoy-18.jpg',
 N'11-15', 4, 3, N'Kombi (Doğalgaz)', 1, N'Kapalı', 1, 0, N'Açık Otopark',
 0, 1, N'Boş', 0, NULL, N'D', N'Kat Mülkiyeti', 0, 1, '2026-10-06'),

(@L4, N'Üsküdar Meydan''a Yakın Kompakt Stüdyo',
 N'Üsküdar iskelesine ve Marmaray''a 3 dakika, ulaşımı çok kolay kompakt stüdyo. Eşyalı teslim. Aidat bilgisi için ev sahibi aranmalıdır.',
 N'Mimar Sinan Mah., Üsküdar / İstanbul', 22000, 22000, 0, 1000, N'1+0',
 38, 32, 41.0260, 29.0160, N'West', 5, 8, 10, N'/images/properties/uskudar-merkez-19.jpg',
 N'16+', 6, 0, N'Merkezi', 1, N'Açık', 0, 1, N'Yok',
 1, 1, N'Boş', 0, NULL, N'D', N'Kat Mülkiyeti', 1, 1, '2026-10-08'),

(@L1, N'Abbasağa Parkı Yanı 1+1 (Kiralandı)',
 N'Abbasağa Parkı''na bakan, aydınlık 1+1. Beşiktaş çarşıya 6 dakika. İlan kiralandığı için yayından kaldırılmıştır.',
 N'Abbasağa Mah., Beşiktaş / İstanbul', 30000, 30000, 700, 1500, N'1+1',
 62, 52, 41.0455, 29.0035, N'South', 7, 8, 9, NULL,
 N'16+', 5, 2, N'Kombi (Doğalgaz)', 1, N'Kapalı', 1, 0, N'Yok',
 0, 1, N'Kiracılı', 0, NULL, N'D', N'Kat Mülkiyeti', 0, 0, '2025-07-15'),

(@L4, N'Fenerbahçe Parkı Yakını 2+1 (Kiralandı)',
 N'Fenerbahçe Parkı''na 4 dakika, deniz esintili, otoparklı 2+1. Kiralandığı için yayından kaldırılmıştır.',
 N'Fenerbahçe Mah., Kadıköy / İstanbul', 41000, 41000, 1400, 1900, N'2+1',
 100, 85, 40.9745, 29.0405, N'South', 9, 6, 6, NULL,
 N'11-15', 6, 3, N'Kombi (Doğalgaz)', 1, N'Kapalı', 1, 1, N'Açık Otopark',
 0, 1, N'Kiracılı', 0, NULL, N'C', N'Kat Mülkiyeti', 0, 0, '2025-05-03');
GO

/* İlçe ve mahalle, örnek adreslerdeki "<Mahalle>, <İlçe> / İstanbul" kalıbından doldurulur.
   Örnek ilanların fotoğrafı yoktur (kartlarda temsili görsel gösterilir). */
UPDATE Properties SET
    Neighborhood = LTRIM(RTRIM(LEFT(Address, CHARINDEX(',', Address) - 1))),
    District = LTRIM(RTRIM(SUBSTRING(Address, CHARINDEX(',', Address) + 1, CHARINDEX('/', Address) - CHARINDEX(',', Address) - 1))),
    ImageUrl = NULL
WHERE Address LIKE N'%,%/%';
GO

/* ---------- Seed: Değerlendirmeler ----------
   İlan ve kullanıcılar başlıkla / e-postayla eşlenir; LandlordId ilanın sahibinden alınır. */
INSERT INTO PropertyReviews (PropertyId, UserId, LandlordId, Rating, HeatingRating, LandlordRating, CleanlinessRating, Comment, CreatedAt, LandlordComment)
SELECT p.PropertyId, u.UserId, p.LandlordId, v.Rating, v.HeatingRating, v.LandlordRating, v.CleanlinessRating, v.Comment, v.CreatedAt, v.LandlordComment
FROM (VALUES
    (N'Moda''da Sakin Sokakta Karakter Dolu 1+1', N'ece.sahin@locus.test', 4, 3, 5, 4,
     N'Mehmet Bey çok ilgili; kombi arızasında aynı gün usta gönderdi. Tek eksi: 5. kata merdivenle çıkmak alışveriş günlerinde yorucu, kuzey cephe olduğu için kışın biraz serin.', CAST('2026-02-11' AS DATETIME), N'Arızalara aynı gün dönüyor, telefonla her zaman ulaşılabiliyor. Kira ödeme günü konusunda da esnek davrandı.'),
    (N'Abbasağa Parkı Yanı 1+1 (Kiralandı)', N'burak.aydin@locus.test', 5, 4, 5, 5,
     N'İki yıl oturdum, depozitom çıkışta tam ve zamanında iade edildi. Ev sahibi kira artışını yasal sınırda tuttu, iletişimi çok net.', CAST('2025-07-20' AS DATETIME), N'Depozito tam ve zamanında iade edildi, kira artışı yasal sınırda kaldı. Güvenilir ve net bir ev sahibi.'),
    (N'Şile MYO Yakını Öğrenci Stüdyosu', N'deniz.ozturk@locus.test', 4, 4, 4, 5,
     N'Kampüse yakın, sessiz bir bina. Aidata internetin dahil olması büyük avantaj; kışın kombi yeterli ısıttı. Mutfak dar ama öğrenci için yeterli.', CAST('2026-06-28' AS DATETIME), N'Mesajlara hızlı dönüyor; taşınma günü anahtar teslimine kendisi geldi ve sayaçları birlikte okuduk.'),
    (N'Ortaköy Boğaz Esintili 1+1', N'selin.koc@locus.test', 3, 3, 4, 3,
     N'Konum harika ama cuma-cumartesi geceleri meydandan gelen ses ciddi. Ayşe Hanım taleplere dönüyor fakat bazen birkaç gün sürüyor.', CAST('2026-01-09' AS DATETIME), N'Kibar ve ilgili ama tamir taleplerinin çözülmesi bazen birkaç gün sürüyor; önemli konuları yazılı iletmek iyi oluyor.'),
    (N'Maslak Plaza Çevresinde Modern 1+1', N'emre.celik@locus.test', 5, 5, 4, 5,
     N'Site yönetimi çok profesyonel, kapalı otopark sayesinde araçla Maslak''a 5 dakikada gidiyorum. Pay ölçerli sistem faturaları adil tutuyor.', CAST('2026-04-17' AS DATETIME), NULL),
    (N'Kuzguncuk''ta Bahçe Manzaralı 2+1', N'ece.sahin@locus.test', 4, 2, 5, 4,
     N'Mahalle büyüleyici, ev sahibi sıcak ve anlayışlı. Ancak eski binada ısı yalıtımı zayıf; ocak ayında doğalgaz faturası beklediğimden yüksek geldi.', CAST('2025-12-22' AS DATETIME), N'Sıcak ve anlayışlı biri. Yalıtım sorununu konuştuk, gelecek yaz mantolama yaptıracağını söyledi.'),
    (N'Ayazağa Rezidans 2+1 Geniş Daire', N'burak.aydin@locus.test', 4, 5, 3, 4,
     N'Daire ve rezidans olanakları beklentinin üzerinde. Depozito iadesi çıkışta iki hafta gecikti, yazılı takip etmem gerekti.', CAST('2026-03-30' AS DATETIME), N'İletişim genel olarak iyi fakat depozito iadesi iki hafta gecikti; çıkışta mutlaka tutanak tutun.'),
    (N'Kozyatağı Metro Yanı Geniş 2+1', N'selin.koc@locus.test', 4, 4, 4, 4,
     N'Metroya gerçekten 4 dakika. Site güvenli, çocuk parkı nedeniyle gündüz biraz hareketli. Can Bey bakım taleplerini düzenli takip ediyor.', CAST('2026-05-14' AS DATETIME), N'Bakım taleplerini düzenli takip ediyor, yıllık kombi bakımını da kendisi organize etti.'),
    (N'İTÜ Ayazağa Kampüsüne Yürüme Mesafesi Stüdyo', N'deniz.ozturk@locus.test', 5, 5, 5, 5,
     N'Erasmus dönemimde geçici devir izni verdi, süreç sorunsuzdu. Fiber internet gerçekten hızlı, kampüse yürüyerek 8 dakika.', CAST('2026-07-03' AS DATETIME), N'Erasmus dönemimde geçici devire izin verdi, sözleşme sürecinde çok yardımcı oldu.'),
    (N'Fenerbahçe Parkı Yakını 2+1 (Kiralandı)', N'emre.celik@locus.test', 5, 4, 5, 5,
     N'Zeynep Hanım her konuda şeffaftı, sözleşme ve aidat dökümlerini önceden paylaştı. Park yürüme mesafesinde, sabah koşuları için ideal.', CAST('2025-05-02' AS DATETIME), N'Her konuda şeffaf; sözleşme ve aidat dökümlerini önceden paylaştı, sorularıma hep aynı gün döndü.'),
    (N'Etiler Cadde Üstü Şık 2+1', N'burak.aydin@locus.test', 4, 5, 4, 5,
     N'Yeni kombi ve yalıtım sayesinde kışın faturalar makul. Cadde üstü olduğu için akşamları biraz kalabalık; ev sahibi profesyonel.', CAST('2026-08-19' AS DATETIME), NULL),
    (N'Ağva Sahile Yakın Doğa Evi 1+1', N'emre.celik@locus.test', 4, 3, 4, 5,
     N'Doğayla iç içe, çok huzurlu. Klima ile ısınmak kışın pahalıya geliyor ve fiber altyapı yok; uzaktan çalışacaklar mobil internete güvenmeli.', CAST('2026-05-26' AS DATETIME), N'Ulaşılabilir ve kibar; klimanın bakımını kiracıya bırakmadan kendisi yaptırdı.')
) AS v(Title, Email, Rating, HeatingRating, LandlordRating, CleanlinessRating, Comment, CreatedAt, LandlordComment)
JOIN Properties p ON p.Title = v.Title
JOIN Users u ON u.Email = v.Email;
GO

/* ---------- Seed: Favoriler ---------- */
INSERT INTO Favorites (UserId, PropertyId)
SELECT u.UserId, p.PropertyId FROM Users u JOIN Properties p ON p.Title IN (N'İTÜ Ayazağa Kampüsüne Yürüme Mesafesi Stüdyo', N'Maslak Plaza Çevresinde Modern 1+1')
WHERE u.Email = N'deniz.ozturk@locus.test';
GO

/* ---------- Doğrulama ---------- */
SELECT COUNT(*) AS ToplamIlan, SUM(CAST(IsActive AS INT)) AS AktifIlan FROM Properties;
SELECT COUNT(*) AS ToplamYorum FROM PropertyReviews;

-- Ev sahibi başına ağırlıklı puan (Genel %40, Ev sahibi %30, Isınma %15, Temizlik %15)
SELECT u.FullName, u.PhoneNumber, COUNT(r.ReviewId) AS YorumSayisi,
       CAST(AVG(r.Rating * 0.40 + r.LandlordRating * 0.30 + r.HeatingRating * 0.15 + r.CleanlinessRating * 0.15) AS DECIMAL(3,1)) AS AgirlikliPuan
FROM Users u
LEFT JOIN PropertyReviews r ON r.LandlordId = u.UserId
WHERE EXISTS (SELECT 1 FROM Properties p WHERE p.LandlordId = u.UserId)
GROUP BY u.FullName, u.PhoneNumber;

SELECT District AS Ilce, COUNT(*) AS IlanSayisi FROM Properties GROUP BY District ORDER BY District;

EXEC sp_FilterProperties @MaxPrice = 40000, @RoomCount = N'1+1', @District = NULL;
GO
