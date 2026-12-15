var BugSplatWebGLLibrary = {
  BugSplatWebGL_Configure: function (configJson, attributesJson) {
    var api = Module['BugSplatWebGL'];
    if (!api) {
      return;
    }
    var config = JSON.parse(UTF8ToString(configJson));
    config['attributes'] = JSON.parse(UTF8ToString(attributesJson));
    api['configure'](config);
  },

  BugSplatWebGL_AddMemoryAttachment: function (fileName, data, size) {
    var api = Module['BugSplatWebGL'];
    if (!api) {
      return 0;
    }
    api['attachMemory'](UTF8ToString(fileName), data, size);
    return 1;
  },

  BugSplatWebGL_RemoveMemoryAttachment: function (fileName) {
    var api = Module['BugSplatWebGL'];
    if (api) {
      api['detachMemory'](UTF8ToString(fileName));
    }
  },

  BugSplatWebGL_Disable: function () {
    var api = Module['BugSplatWebGL'];
    if (api) {
      api['disable']();
    }
  }
};

mergeInto(LibraryManager.library, BugSplatWebGLLibrary);
