import { bootstrapApplication } from '@angular/platform-browser';
import { appConfig } from './app/app.config';
import { App } from './app/app';
import { environment } from './environments/environment';

bootstrapApplication(App, appConfig).catch((err) => console.error(err));

// Xyra voice assistant: its button script comes through the X-Zone API (/xyra/widget.js), so it works the same
// locally (http://localhost:5000) and on the live server. It only shows for signed-in users; if Xyra is not
// running, the script does nothing and the site is unaffected.
const xyra = document.createElement('script');
xyra.src = environment.fileBaseUrl + '/xyra/widget.js';
xyra.defer = true;
document.body.append(xyra);
