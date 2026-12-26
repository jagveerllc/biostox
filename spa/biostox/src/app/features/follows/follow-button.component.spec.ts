import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideTestFollows, testFollow } from '@/core/follows/follows.testing';
import { FollowButtonComponent } from './follow-button.component';

@Component({
  imports: [FollowButtonComponent],
  template: `
    <div (click)="clicks = clicks + 1">
      <app-follow-button kind="structure" targetId="heart" label="Heart" />
      <app-follow-button
        kind="subject"
        targetId="organization-0123456789abcdef"
        label="Moderna"
        compact
      />
      <app-follow-button kind="development" targetId="ctg-nct00000001" label="A study" />
      <app-follow-button kind="domain" targetId="food" label="Food" />
      <app-follow-button kind="domain" targetId="food" label="Food" [team]="true" />
    </div>
  `,
})
class Host {
  clicks = 0;
}

function render() {
  const follows = provideTestFollows({
    follows: [
      testFollow(),
      testFollow({ id: 'shared', kind: 'domain', targetId: 'food', label: 'Food', team: true }),
    ],
  });
  TestBed.configureTestingModule({ providers: [follows] });
  const fixture = TestBed.createComponent(Host);
  fixture.detectChanges();
  const buttons = [...(fixture.nativeElement as HTMLElement).querySelectorAll('button')];
  return { fixture, buttons, follows };
}

describe('Follow button', () => {
  it('is a toggle named after its target, pressed when followed', () => {
    const { buttons } = render();
    expect(buttons[0].getAttribute('aria-label')).toBe('Following Heart');
    expect(buttons[0].getAttribute('aria-pressed')).toBe('true');
    expect(buttons[0].textContent?.trim()).toBe('Following');
    expect(buttons[1].getAttribute('aria-label')).toBe('Follow Moderna');
    expect(buttons[1].getAttribute('aria-pressed')).toBe('false');
    expect(buttons[1].textContent?.trim()).toBe('');
    expect(buttons[1].title).toContain('Follow Moderna in New');
  });

  it('watches a development', () => {
    const { buttons, follows } = render();
    expect(buttons[2].getAttribute('aria-label')).toBe('Watch A study');
    expect(buttons[2].textContent?.trim()).toBe('Watch');
    expect(buttons[2].title).toContain('its changes show in New');
    buttons[2].click();
    expect(follows.toggled).toEqual(['development:ctg-nct00000001']);
  });

  it('follows for the person, or with team for the team', () => {
    const { buttons, follows } = render();
    expect(buttons[3].getAttribute('aria-pressed')).toBe('false');
    expect(buttons[3].title).toContain('Your team follows Food');
    expect(buttons[4].getAttribute('aria-label')).toBe('Following Food for the team');
    expect(buttons[4].getAttribute('aria-pressed')).toBe('true');
    buttons[4].click();
    expect(follows.toggled).toEqual(['team:domain:food']);
  });

  it('toggles its own target without activating what it sits in', () => {
    const { fixture, buttons, follows } = render();
    buttons[1].click();
    buttons[0].click();
    expect(follows.toggled).toEqual(['subject:organization-0123456789abcdef', 'structure:heart']);
    expect(fixture.componentInstance.clicks).toBe(0);
  });
});
