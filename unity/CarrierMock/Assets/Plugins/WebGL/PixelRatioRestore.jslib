// unityroom の遊ぶ画面はスマホで config.devicePixelRatio = 1 にし、細かい画面でも見た目の点の数でしか描かず字がにじんだ（20261128-1dc75076）。
// 端末本来の比に戻す。描く点の数が増えすぎないよう上限は 2。戻したら 1、戻す必要が無ければ 0 を返す
mergeInto(LibraryManager.library, {
  PixelRatioRestore_Js: function () {
    try {
      var want = Math.min(window.devicePixelRatio || 1, 2);
      var now = Module.devicePixelRatio || window.devicePixelRatio || 1;
      if (now >= want) return 0;
      Module.devicePixelRatio = want;
      return 1;
    } catch (e) { return 0; }
  }
});
