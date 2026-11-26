import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { ApiService, Badge, JobRun, errorMessage } from '@oms/shared';

@Component({
  selector: 'app-jobs',
  imports: [Badge, DatePipe],
  template: `
    <div class="page-head"><h1>Batch jobs</h1><button class="btn" (click)="load()">Refresh</button></div>
    <div class="alert info">
      The batch jobs run as ECS Fargate tasks on a schedule: <strong>anb-cash-deposit</strong> and <strong>anb-withdrawals</strong> every 30 minutes,
      <strong>apx-sync</strong> every hour. To run one now, use the <em>Run batch job</em> GitHub workflow (or <code>dotnet run --project jobs/Oms.Jobs -- &lt;job&gt;</code> locally).
    </div>
    @if (error()) { <div class="alert error">{{ error() }}</div> }
    <div class="card">
      <table>
        <thead><tr><th>#</th><th>Job</th><th>Status</th><th class="num">Items</th><th>Summary</th><th>Started</th><th>Finished</th></tr></thead>
        <tbody>
          @for (j of runs(); track j.jobName + j.id) {
            <tr><td>{{ j.id }}</td><td>{{ j.jobName }}</td><td><oms-badge [value]="j.status" /></td><td class="num">{{ j.itemsProcessed }}</td>
              <td class="small">{{ j.message }}</td><td class="small">{{ j.startedAt | date: 'medium' }}</td><td class="small">{{ j.finishedAt | date: 'mediumTime' }}</td></tr>
          } @empty { <tr><td colspan="7" class="muted">No job runs yet.</td></tr> }
        </tbody>
      </table>
    </div>
  `,
})
export class JobsPage {
  private readonly api = inject(ApiService);
  protected readonly runs = signal<JobRun[]>([]);
  protected readonly error = signal('');

  constructor() { this.load(); }

  load() {
    this.api.jobRuns().subscribe({ next: (r) => this.runs.set(r), error: (e) => this.error.set(errorMessage(e)) });
  }
}
