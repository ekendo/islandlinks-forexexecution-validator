const { isIP } = require('node:net');

function validatorOrigin(profile, value) {
  const local = ['127.0.0.1', '10.0.2.2', 'localhost'];
  if (profile !== 'local' && profile !== 'hosted')
    throw new Error('Choose the local or hosted validator build profile.');

  const url = new URL(value ?? (profile === 'local' ? 'http://127.0.0.1:5081' : ''));
  if (url.username || url.password || url.pathname !== '/' || url.search || url.hash)
    throw new Error('Set VALIDATOR_API_BASE_URL to an API origin.');

  const host = url.hostname;
  if (profile === 'hosted') {
    if (url.protocol !== 'https:' || isIP(host) || !/^[a-z0-9-]+(?:\.[a-z0-9-]+)+$/.test(host) ||
        /\.(localhost|local|internal|lan|home|test|invalid|onion|arpa)$/.test(host))
      throw new Error('The hosted tester build requires a non-local HTTPS API origin.');
  } else if (url.protocol !== 'http:' || !local.includes(host)) {
    throw new Error('The local validator build requires an Android loopback or emulator origin.');
  }

  return url.origin;
}

module.exports = { validatorOrigin };
