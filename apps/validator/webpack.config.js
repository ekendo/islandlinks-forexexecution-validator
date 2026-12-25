const nativeWebpack = require('@nativescript/webpack');
const { DefinePlugin } = require('webpack');
const { validatorOrigin } = require('./build-profile.cjs');

module.exports = (env) => {
  const origin = validatorOrigin(process.env.VALIDATOR_BUILD_PROFILE ?? 'local', process.env.VALIDATOR_API_BASE_URL);
  nativeWebpack.init(env);
  nativeWebpack.chainWebpack(config => {
    config.plugin('validator-build-config').use(DefinePlugin, [{
      VALIDATOR_API_BASE_URL: JSON.stringify(origin),
    }]);
  });
  return nativeWebpack.resolveConfig();
};
