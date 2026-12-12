// 「同じ条件でもう一度」（EndingView）の種を、ページの読み直しをまたいで 1 回だけ渡す（RetrySeed.cs）。
// sessionStorage はタブを閉じると消えるので、読み直しの後に残らない。読んだら消す
mergeInto(LibraryManager.library, {
  CarrierRetrySeed_Store: function (ptr) {
    try { window.sessionStorage.setItem('carrierRetrySeed', UTF8ToString(ptr)); } catch (e) {}
  },
  CarrierRetrySeed_Take: function () {
    var v = null;
    try {
      v = window.sessionStorage.getItem('carrierRetrySeed');
      window.sessionStorage.removeItem('carrierRetrySeed');
    } catch (e) {}
    if (!v) v = '';
    var n = lengthBytesUTF8(v) + 1;
    var p = _malloc(n);
    stringToUTF8(v, p, n);
    return p;
  }
});
