import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, AskResult, Candidate, Job, RankedCandidate } from './api.service';

interface SavedJob { id: string; title: string; }

const SAMPLE_JD = `We are hiring a Backend .NET Developer (3+ years) to build APIs for a recruitment SaaS.
Must have: C#, ASP.NET Core Web API, SQL Server, REST, Git.
Nice to have: Angular or React, MongoDB, microservices, Azure/AWS, Docker, unit testing.
You will design APIs, optimize database queries and integrate third-party services such as resume parsers.`;

@Component({
  selector: 'app-root',
  imports: [FormsModule],
  templateUrl: './app.html'
})
export class App implements OnInit {
  private api = inject(ApiService);

  // Server status (free hosting sleeps when idle)
  serverState = signal<'checking' | 'waking' | 'ready' | 'down'>('checking');

  // Jobs
  samples = signal<Job[]>([]);
  myJobs = signal<SavedJob[]>(this.loadSavedJobs());
  job = signal<Job | null>(null);
  creating = signal(false);
  newTitle = '';
  newDescription = '';

  // Candidates and results
  candidates = signal<Candidate[]>([]);
  ranked = signal<RankedCandidate[]>([]);
  notice = signal<string | null>(null);
  expanded = signal<string | null>(null);

  // Upload
  uploadErrors = signal<string[]>([]);
  dragOver = signal(false);
  pasteMode = signal(false);
  pasteName = '';
  pasteText = '';

  // Ask AI
  question = '';
  answer = signal<AskResult | null>(null);
  suggestions = [
    'Who has the most Angular experience?',
    'Which candidates have cloud (Azure/AWS) experience?',
    'Who would need the most training for this role?'
  ];

  // Busy flags and errors
  busy = signal<'' | 'loading' | 'creating' | 'uploading' | 'ranking' | 'asking'>('');
  error = signal<string | null>(null);

  readonly isSample = computed(() => this.job()?.isSample ?? false);
  readonly hoursLeft = computed(() => {
    const exp = this.job()?.expiresAt;
    return exp ? Math.max(0, Math.round((new Date(exp).getTime() - Date.now()) / 3_600_000)) : null;
  });

  ngOnInit(): void {
    const slow = setTimeout(() => this.serverState.set('waking'), 3000);
    this.api.health().subscribe({
      next: () => { clearTimeout(slow); this.serverState.set('ready'); this.loadSamples(); },
      error: () => { clearTimeout(slow); this.serverState.set('down'); }
    });
  }

  retryServer(): void { this.serverState.set('checking'); this.ngOnInit(); }

  private loadSamples(): void {
    this.api.samples().subscribe({
      next: s => {
        this.samples.set(s);
        if (!this.job() && s.length) this.openJob(s[0].id);
      },
      error: e => this.error.set(e.message)
    });
  }

  openJob(id: string): void {
    this.creating.set(false);
    this.error.set(null);
    this.busy.set('loading');
    this.api.job(id).subscribe({
      next: job => {
        this.job.set(job);
        this.ranked.set([]);
        this.answer.set(null);
        this.notice.set(null);
        this.uploadErrors.set([]);
        this.refreshCandidates();
        this.busy.set('');
      },
      error: e => {
        this.busy.set('');
        this.error.set(e.message);
        this.forgetJob(id);
      }
    });
  }

  startCreate(): void {
    this.creating.set(true);
    this.job.set(null);
    this.error.set(null);
  }

  useSampleJd(): void {
    this.newTitle = 'Backend .NET Developer';
    this.newDescription = SAMPLE_JD;
  }

  createJob(): void {
    this.busy.set('creating');
    this.error.set(null);
    this.api.createJob(this.newTitle, this.newDescription).subscribe({
      next: job => {
        this.busy.set('');
        this.saveJob({ id: job.id, title: job.title });
        this.newTitle = '';
        this.newDescription = '';
        this.openJob(job.id);
      },
      error: e => { this.busy.set(''); this.error.set(e.message); }
    });
  }

  refreshCandidates(): void {
    const job = this.job();
    if (!job) return;
    this.api.candidates(job.id).subscribe({
      next: c => this.candidates.set(c),
      error: e => this.error.set(e.message)
    });
  }

  onFiles(list: FileList | null): void {
    const job = this.job();
    if (!job || !list?.length) return;
    this.busy.set('uploading');
    this.uploadErrors.set([]);
    this.error.set(null);
    this.api.upload(job.id, Array.from(list).slice(0, 5)).subscribe({
      next: r => {
        this.busy.set('');
        this.uploadErrors.set(r.errors);
        this.ranked.set([]);
        this.refreshCandidates();
      },
      error: e => { this.busy.set(''); this.error.set(e.message); }
    });
  }

  onDrop(event: DragEvent): void {
    event.preventDefault();
    this.dragOver.set(false);
    this.onFiles(event.dataTransfer?.files ?? null);
  }

  addPasted(): void {
    const job = this.job();
    if (!job) return;
    this.busy.set('uploading');
    this.error.set(null);
    this.api.addText(job.id, this.pasteName, this.pasteText).subscribe({
      next: () => {
        this.busy.set('');
        this.pasteName = '';
        this.pasteText = '';
        this.pasteMode.set(false);
        this.ranked.set([]);
        this.refreshCandidates();
      },
      error: e => { this.busy.set(''); this.error.set(e.message); }
    });
  }

  removeCandidate(c: Candidate): void {
    const job = this.job();
    if (!job) return;
    this.api.deleteCandidate(job.id, c.id).subscribe({
      next: () => { this.ranked.set([]); this.refreshCandidates(); },
      error: e => this.error.set(e.message)
    });
  }

  rank(): void {
    const job = this.job();
    if (!job) return;
    this.busy.set('ranking');
    this.error.set(null);
    this.api.rank(job.id).subscribe({
      next: r => {
        this.busy.set('');
        this.ranked.set(r.candidates);
        this.notice.set(r.notice);
        this.expanded.set(r.candidates[0]?.id ?? null);
        this.refreshCandidates();
      },
      error: e => { this.busy.set(''); this.error.set(e.message); }
    });
  }

  toggle(id: string): void { this.expanded.set(this.expanded() === id ? null : id); }

  ask(q?: string): void {
    const job = this.job();
    if (q) this.question = q;
    if (!job || this.question.trim().length < 3) return;
    this.busy.set('asking');
    this.error.set(null);
    this.answer.set(null);
    this.api.ask(job.id, this.question.trim()).subscribe({
      next: a => { this.busy.set(''); this.answer.set({ ...a, answer: this.cleanMarkdown(a.answer) }); },
      error: e => { this.busy.set(''); this.error.set(e.message); }
    });
  }

  /** The LLM sometimes answers in Markdown; show it as clean plain text. */
  private cleanMarkdown(text: string): string {
    return text.replace(/\*\*(.+?)\*\*/g, '$1').replace(/^\s*[*-]\s+/gm, '• ');
  }

  scoreClass(score: number | null): string {
    if (score === null) return 'none';
    return score >= 75 ? 'high' : score >= 50 ? 'mid' : 'low';
  }

  // ---- "My jobs" are remembered in this browser only ----
  private loadSavedJobs(): SavedJob[] {
    try { return JSON.parse(localStorage.getItem('recruitai.jobs') ?? '[]'); } catch { return []; }
  }
  private persist(jobs: SavedJob[]): void {
    this.myJobs.set(jobs);
    try { localStorage.setItem('recruitai.jobs', JSON.stringify(jobs)); } catch { /* storage unavailable */ }
  }
  private saveJob(j: SavedJob): void { this.persist([j, ...this.myJobs().filter(x => x.id !== j.id)].slice(0, 10)); }
  private forgetJob(id: string): void { this.persist(this.myJobs().filter(x => x.id !== id)); }
}
