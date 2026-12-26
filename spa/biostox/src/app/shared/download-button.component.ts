import type { HttpResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, input, signal } from '@angular/core';
import { attachmentName, saveBlob } from '@jagveerllc/platform/ui';
import type { Observable } from 'rxjs';

/** Downloads a file from the API under the name that the API gives it. The error interceptor shows a failure. */
@Component({
  selector: 'app-download-button',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <button
      type="button"
      class="btn btn-secondary btn-sm"
      data-testid="download"
      [disabled]="preparing()"
      [attr.aria-busy]="preparing() || null"
      (click)="download()"
    >
      {{ preparing() ? 'Preparing…' : label() }}
    </button>
  `,
})
export class DownloadButtonComponent {
  readonly file = input.required<() => Observable<HttpResponse<Blob>>>();
  readonly label = input('Download CSV');
  readonly preparing = signal(false);

  download(): void {
    if (this.preparing()) return;
    this.preparing.set(true);
    this.file()().subscribe({
      next: (response) => {
        this.preparing.set(false);
        if (response.body) saveBlob(response.body, attachmentName(response, 'biostox'));
      },
      error: () => this.preparing.set(false),
    });
  }
}
