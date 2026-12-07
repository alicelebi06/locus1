window.LOCUS = {
  campuses: [{ key: 'itu-ayazaga', name: 'İTÜ Ayazağa Kampüsü', lat: 41.1055, lng: 29.0225 }, { key: 'isik-sile', name: 'Işık Şile', lat: 41.17, lng: 29.564 }],
  searchUrl: '/Property/FilterProperties', aiUrl: '/Property/GetAiAnalysis', recommendUrl: '/Property/Recommend', editUrl: '/Property/Edit', aiEnabled: true,
  transitUrl: '/Property/GetTransitRoutes', reviewsUrl: '/Property/GetReviews', addReviewUrl: '/Property/AddReview', deleteReviewUrl: '/Property/DeleteReview',
  favoriteUrl: '/Property/ToggleFavorite', saveQuizUrl: '/Account/SaveQuiz', loginUrl: '/Account/Login', landlordUrl: '/profil/', antiforgery: 'x',
  user: { id: 5, name: 'Deniz Öztürk' },
  serverProfile: { target: 'itu-ayazaga', mode: 'Transit', lifestyle: 'Quiet', schedule: 'NightOwl', light: 'High', targetName: null, targetLat: null, targetLng: null },
  focusId: 0, forceOnboarding: false
};
window.LOCUS_GEO_URL = '/Geo/Search';
