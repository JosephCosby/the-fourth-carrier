// 光ありの絵の段の上限（WebGL2 の MAX_SAMPLES）。読めないときは 0（RoomMsaa は上限を既定の 8 のままにする）
mergeInto(LibraryManager.library, {
  RoomMsaaLimit: function () {
    try {
      if (typeof WebGL2RenderingContext !== 'undefined' && GLctx instanceof WebGL2RenderingContext) {
        var n = GLctx.getParameter(0x8D57);
        return typeof n === 'number' ? n : 0;
      }
    } catch (e) {}
    return 0;
  }
});
