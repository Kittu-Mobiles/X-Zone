export const environment = {
  production: false,
  appName: 'X-Zone',

  apiUrl: 'http://localhost:5000/api',
  fileBaseUrl: 'http://localhost:5000',
  // Photos are stored on the disk of the server they were uploaded to. Uploads made on the live
  // site are not in the local wwwroot/uploads folder, so locally a missing photo is loaded from
  // the live API instead. Set to '' to turn this off.
  fileFallbackUrl: 'https://xzoneapi.cortracker360.com',
  //  apiUrl: 'https://xzoneapi.cortracker360.com/api',
  //  fileBaseUrl: 'https://xzoneapi.cortracker360.com'

};
