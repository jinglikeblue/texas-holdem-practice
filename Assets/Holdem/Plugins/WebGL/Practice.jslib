// Save each completed hand to IndexedDB while the page is still open.
mergeInto(LibraryManager.library, {
    HoldemFlushStorage: function () {
        if (Module.holdemSaving) {
            Module.holdemPending = true;
            return;
        }
        function save() {
            Module.holdemSaving = true;
            Module.holdemPending = false;
            FS.syncfs(false, function (error) {
                Module.holdemSaving = false;
                if (error) {
                    SendMessage('Practice', 'StorageFailed', String(error));
                } else if (Module.holdemPending) {
                    save();
                }
            });
        }
        save();
    },

    // CSS viewport units matter for touch targets on high-density mobile screens.
    HoldemPixelRatio: function () {
        var canvas = Module.canvas;
        return canvas.clientWidth ? canvas.width / canvas.clientWidth : 1;
    }
});
