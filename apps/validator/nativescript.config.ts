import type { NativeScriptConfig } from '@nativescript/core';

export default {
  id: 'com.yournerds.forexexecution.validator',
  appPath: 'src',
  appResourcesPath: 'App_Resources',
  android: {
    v8Flags: '--expose_gc',
    markingMode: 'none',
  },
} satisfies NativeScriptConfig;
