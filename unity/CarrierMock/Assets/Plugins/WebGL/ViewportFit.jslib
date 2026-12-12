// スマホの unityroom はゲームのページ（〜.play.unityroom.com）を直に開き、そのページに viewport の meta が無い。iPhone の Safari は幅 980 の
// 仮の画面で組んで縮めて見せ、向きを変えると拡大率が残る（20261202-bd02edc5・scratch/ios-pinch/research.md・案 A 20261203-420e5929）。
// 指で触る端末だけ、画面の幅の指定を足し、ゲームの絵を 16:9（960×540 の設計）のまま画面の中央にいっぱいに置き、向きや大きさが変わったら置き直す。
// 寸法は拡大で変わらない documentElement.clientWidth/Height から取る（visualViewport だとピンチの間に絵が追いかける・レビュー 4f67b796 の P2）。
// viewport-fit=cover は付けない（unityroom のページは安全域の余白を取らず、ノッチの下まで絵が伸びる・同 P1）
mergeInto(LibraryManager.library, {
  ViewportFit_Js: function () {
    try {
      if (!window.matchMedia || !window.matchMedia('(pointer: coarse)').matches) return 0;
      var meta = document.querySelector('meta[name=viewport]');
      if (!meta) {
        meta = document.createElement('meta');
        meta.setAttribute('name', 'viewport');
        document.head.appendChild(meta);
      }
      meta.setAttribute('content', 'width=device-width, initial-scale=1');
      var fit = function () {
        try {
          var canvas = (typeof Module !== 'undefined' && Module.canvas) || document.querySelector('canvas');
          if (!canvas) return;
          var w = document.documentElement.clientWidth || window.innerWidth;
          var h = document.documentElement.clientHeight || window.innerHeight;
          if (w <= 0 || h <= 0) return;
          var s = Math.min(w / 960, h / 540);
          var cw = Math.floor(960 * s), ch = Math.floor(540 * s);
          canvas.style.position = 'fixed';
          canvas.style.left = Math.floor((w - cw) / 2) + 'px';
          canvas.style.top = Math.floor((h - ch) / 2) + 'px';
          canvas.style.width = cw + 'px';
          canvas.style.height = ch + 'px';
          document.documentElement.style.overflow = 'hidden';
          document.body.style.overflow = 'hidden';
          document.body.style.margin = '0';
        } catch (e) {}
      };
      var later = function () { setTimeout(fit, 50); setTimeout(fit, 400); };
      window.addEventListener('orientationchange', later);
      window.addEventListener('resize', later);
      fit();
      later();
      return 1;
    } catch (e) { return 0; }
  }
});
