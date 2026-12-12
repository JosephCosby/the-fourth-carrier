// unityroom の遊ぶ画面は包みのページが unityroom の物で、試作サーバのページ（showcase の index.html 43〜56 行）にある全画面の処理が入らない（20261202-efc67927・人が案 A を選んだ）。
// 指で触る端末だけ、最初に指を離したとき（pointerup）にゲームの文書を全画面にし、通れば横向きに固定する。登録は 1 回だけで、ゲームへの入力は止めない。既に全画面か、ホーム画面から開いた（standalone）なら何もしない
mergeInto(LibraryManager.library, {
  FullscreenOnTap_Js: function () {
    try {
      if (!window.matchMedia || !window.matchMedia('(pointer: coarse)').matches) return 0;
      if (window.matchMedia('(display-mode: standalone)').matches) return 0;
      var once = function () {
        document.removeEventListener('pointerup', once, true);
        if (document.fullscreenElement || document.webkitFullscreenElement) return;
        var el = document.documentElement;
        var request = el.requestFullscreen || el.webkitRequestFullscreen;
        if (!request) return;
        try {
          var p = request.call(el);
          var lock = function () { try { if (screen.orientation && screen.orientation.lock) screen.orientation.lock('landscape').catch(function () {}); } catch (e) {} };
          if (p && p.then) p.then(lock).catch(function () {}); else lock();
        } catch (e) {}
      };
      document.addEventListener('pointerup', once, true);
      return 1;
    } catch (e) { return 0; }
  }
});
