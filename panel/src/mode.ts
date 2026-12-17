// ?mock=1 ile açılınca ağ yerine bellek içi örnek veri kullanılır
// (yalnız arayüz geliştirme ve ekran görüntüsü için)
export const isMock = new URLSearchParams(window.location.search).get('mock') === '1'
