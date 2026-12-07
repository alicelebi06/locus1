// ---- Leaflet / Chart.js taklitleri (yalnızca çağrıların hata vermediğini sınamak için)
(function () {
  const chain = () => new Proxy(function () {}, {
    get: (t, k) => k === 'then' ? undefined : (k === 'getBounds' ? () => bounds() : (k === 'getLatLng' ? () => ({ lat: 41, lng: 29 }) : chain())),
    apply: () => chain()
  });
  const bounds = () => ({ extend() { return this; }, isValid: () => true });
  window.L = {
    map: () => chain(), tileLayer: () => chain(), marker: () => chain(), divIcon: () => ({}), circleMarker: () => chain(),
    polyline: () => chain(), layerGroup: () => chain(), circle: () => chain(), geoJSON: () => chain(),
    latLngBounds: () => bounds(), latLng: (a, b) => ({ lat: a, lng: b }), control: { zoom: () => chain() }
  };
  window.Chart = function () { return { data: {}, update() {} }; };
  window.ResizeObserver = class { observe() {} };

  // ---- sahte sunucu
  const img = c => 'data:image/svg+xml,' + encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" width="40" height="30"><rect width="40" height="30" fill="${c}"/></svg>`);
  const prop = (id, extra) => Object.assign({
    propertyId: id, listingNumber: 1026001000 + id, landlordId: 1, title: 'İlan ' + id, description: 'Metroya yakın, sessiz', address: 'Moda, Kadıköy / İstanbul',
    district: 'Kadıköy', neighborhood: 'Moda', rentPrice: 25000, deposit: 25000, dues: 500, estimatedUtilities: 1500, latitude: 40.982, longitude: 29.026,
    facade: 'South', quietScore: 4, socialScore: 9, transitScore: 8, imageUrl: null, isActive: true, createdAt: '2026-09-01T00:00:00',
    roomCount: '2+1', grossSquareMeters: 90, netSquareMeters: 75, buildingAge: '6-10', totalFloors: 5, floorNumber: 2, heatingType: 'Kombi (Doğalgaz)',
    bathroomCount: 1, toiletCount: 1, kitchenType: 'Kapalı', hasBalcony: true, hasElevator: false, parkingType: 'Yok', isFurnished: true,
    hasFiberInternet: true, usageStatus: 'Boş', isInComplex: false, complexName: null, energyRating: 'C', deedStatus: 'Kat Mülkiyeti', isSubletAllowed: false,
    landlordName: 'Mehmet Yılmaz', landlordRating: 4.5, landlordReviewCount: 2, isFavorite: false, matchScore: 88, matchReasons: ['☕ Moda: sosyal'],
    commuteMinutes: 35, monthlyFuelCost: 0, monthlyParkingCost: 0, monthlyTransportCost: 1540, photos: [], vibeArea: 'Moda', vibeCategory: 'Sosyal & hareketli',
    floorLabel: '2. kat', totalMonthlyCost: 28540
  }, extra);
  const props = [
    prop(1, { imageUrl: img('#f00'), photos: [
      { photoId: 1, propertyId: 1, roomType: 'Salon', caption: 'Ferah', isCover: true, url: img('#f00') },
      { photoId: 2, propertyId: 1, roomType: 'Banyo', caption: null, isCover: false, url: img('#0f0') },
      { photoId: 3, propertyId: 1, roomType: 'Tuvalet (WC)', caption: null, isCover: false, url: img('#00f') }] }),
    prop(2, { landlordId: 5, facade: 'East', district: 'Üsküdar', neighborhood: 'Altunizade', vibeArea: 'Altunizade', vibeCategory: 'Sessiz & sakin', quietScore: 8, socialScore: 4, floorNumber: 0 }),
    prop(3, { facade: 'North', floorNumber: 6, totalFloors: 8 })
  ];
  for (let i = 4; i <= 21; i++) props.push(prop(i, {}));
  window.__calls = [];
  const json = (o, status = 200) => Promise.resolve(new Response(JSON.stringify(o), { status, headers: { 'Content-Type': 'application/json' } }));
  window.fetch = (url, opts) => {
    window.__calls.push(String(url));
    const u = String(url);
    if (u.startsWith('/Property/FilterProperties')) return json({
      target: { key: 'itu-ayazaga' }, transitFare: 35, fuel: { pricePerLiter: 52, litersPer100Km: 7.5, days: 22 },
      understood: ['d:Kadıköy', '2+1', 'Eşyalı', 'w:metroya'],
      recommendations: { source: 'rules', summary: '3 ilan arasından seçtim.', picks: [
        { propertyId: 1, title: 'İlan 1', headline: '%88 uyum', reasons: ['📍 Moda', '🧭 35 dk'], caution: '⚠️ Fiber yok', score: 90 },
        { propertyId: 2, title: 'İlan 2', headline: '%80 uyum', reasons: ['📍 Altunizade'], caution: null, score: 80 }] },
      properties: props });
    if (u.startsWith('/Property/Recommend')) return json({ source: 'gemini', summary: 'AI özeti', picks: [{ propertyId: 3, title: 'İlan 3', headline: 'AI', reasons: ['a'], caution: null, score: 70 }] });
    if (u.startsWith('/Property/GetReviews')) return json({ reviews: [{ reviewId: 1, rating: 4, heatingRating: 4, landlordRating: 5, cleanlinessRating: 4, comment: '', landlordComment: 'İyi ev sahibi', createdAt: '2026-01-01', weighted: 4.3, isMine: false, reviewer: 'Ece Ş.' }],
      summary: { count: 1, weighted: 4.3 }, landlord: { id: 1 }, canReview: true, isOwner: false, signedIn: true });
    if (u.startsWith('/Property/GetTransitRoutes')) {
      const t = (h, m) => `2026-12-02T${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}:00+03:00`;
      return json({ campus: 'İTÜ', departAt: t(8, 0), local: { state: 'ready', message: 'hazır', stops: 15000, routes: 800, trips: 1, stale: true, validFrom: null, validTo: '2024-03-01' },
        itineraries: [{ start: t(8, 3), end: t(9, 15), minutes: 72, transfers: 1, boardings: 2, estimatedFare: 70, source: 'İBB / İETT', legs: [
          { mode: 'WALK', isTransit: false, line: null, color: null, textColor: null, headsign: null, agency: null, from: 'Ev', to: 'Moda', start: t(8, 3), end: t(8, 7), minutes: 4, stops: 0, distanceMeters: 300, polyline: null, precision: 6, points: [[40.98, 29.02], [40.981, 29.021]] },
          { mode: 'BUS', isTransit: true, line: '139T', color: null, textColor: null, headsign: 'Kadıköy', agency: 'İETT', from: 'Moda', to: 'Kadıköy', start: t(8, 7), end: t(8, 57), minutes: 50, stops: 22, distanceMeters: null, polyline: null, precision: 6, points: [[40.981, 29.021], [40.99, 29.03]] },
          { mode: 'SUBWAY', isTransit: true, line: 'M4', color: '#e5007d', textColor: '#ffffff', headsign: null, agency: null, from: 'Kadıköy', to: 'Ünalan', start: t(9, 0), end: t(9, 12), minutes: 12, stops: 5, distanceMeters: null, polyline: '_p~iF~ps|U_ulLnnqC', precision: 5, points: null }] }] });
    }
    if (u.startsWith('/Property/GetAiAnalysis')) return json({ analysis: '- ⚠️ a\n- ✅ b', source: 'rules' });
    if (u.startsWith('/Geo/Search')) return json({ places: [{ name: 'Kadıköy İskele', detail: 'Kadıköy, İstanbul', lat: 40.99, lng: 29.02, kind: '⛴️', district: 'Kadıköy' }] });
    if (u.startsWith('/Account/SaveQuiz')) return json({ saved: true });
    if (u.startsWith('/Property/AddReview')) return json({ saved: true });
    if (u.startsWith('/Property/ToggleFavorite')) return json({ isFavorite: true });
    if (u.includes('nominatim') || u.includes('routing.openstreetmap')) return json({});
    return json({ error: 'yok' }, 404);
  };
})();
