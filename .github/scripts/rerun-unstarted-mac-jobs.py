#!/usr/bin/env python3
"""Rerun Mac jobs that GitHub cancelled because it had no Mac free.

GitHub gives up on a job after about 15 minutes without a machine and marks the
whole run as failed, although no test ran. This reruns only those jobs, one at a
time, and never a job that started: a real test failure stays red.

  rerun-unstarted-mac-jobs.py RUN_ID            rerun until it starts or gives up
  rerun-unstarted-mac-jobs.py RUN_ID --dry-run  only say what would be rerun

Uses the gh command line tool and GITHUB_REPOSITORY.
"""
import argparse
import json
import os
import subprocess
import time

MAX_ATTEMPTS = 5  # attempts of one run in total, counting the first
POLL_SECONDS = 60
# GitHub's own words on a job it never found a machine for. A job cancelled by a
# person or by a newer push says something else, and is left alone.
NO_MACHINE = 'was not acquired by Runner'


def api(path, *options):
    result = subprocess.run(['gh', 'api', path, *options], check=True,
                            stdout=subprocess.PIPE, encoding='utf-8')
    return json.loads(result.stdout) if result.stdout.strip() else None


class GitHub:
    def __init__(self, repository):
        self.base = f'repos/{repository}'

    def run(self, run_id):
        return api(f'{self.base}/actions/runs/{run_id}')

    def newest_commit(self, branch):
        return api(f'{self.base}/commits/{branch}')['sha']

    def jobs(self, run_id):
        pages = api(f'{self.base}/actions/runs/{run_id}/jobs?filter=latest&per_page=100',
                    '--paginate', '--slurp')
        return [job for page in pages for job in page['jobs']]

    def messages(self, job_id):
        return [note['message'] or '' for note in api(f'{self.base}/check-runs/{job_id}/annotations')]

    def rerun(self, job_id):
        api(f'{self.base}/actions/jobs/{job_id}/rerun', '--method', 'POST')


def never_started(github, job):
    return (job['conclusion'] in ('cancelled', 'failure')
            and not job['steps']
            and any(label.startswith('macos') for label in job['labels'])
            and any(NO_MACHINE in message for message in github.messages(job['id'])))


def next_job(github, run):
    """The job to rerun now, or None, and the reason."""
    if run['event'] not in ('push', 'schedule'):
        return None, f'the run was started by {run["event"]}, not by a push or the schedule'
    if run['conclusion'] != 'failure':
        return None, f'the run ended as {run["conclusion"]}'
    waiting = [job for job in github.jobs(run['id']) if never_started(github, job)]
    if not waiting:
        return None, 'every Mac job got a machine, so any failure left is a real one'
    if run['run_attempt'] >= MAX_ATTEMPTS:
        return None, f'gave up after {MAX_ATTEMPTS} attempts without a free Mac'
    # A rerun joins the workflow's concurrency group, so one for an old commit
    # could cancel the checks of the newest commit.
    if run['head_sha'] != github.newest_commit(run['head_branch']):
        return None, 'a newer commit has its own checks'
    return waiting[0], 'GitHub had no Mac free'


def wait_for(github, run_id, attempt, sleep):
    """The run once the given attempt has finished."""
    while True:
        sleep(POLL_SECONDS)
        try:
            run = github.run(run_id)
        except subprocess.CalledProcessError:
            continue  # GitHub did not answer; the job's time limit bounds this
        if run['run_attempt'] >= attempt and run['status'] == 'completed':
            return run


def retry(github, run_id, dry_run=False, sleep=time.sleep):
    run = github.run(run_id)
    if run['status'] != 'completed':
        print(f'{run["name"]}: still running, nothing to do')
        return
    while True:
        job, reason = next_job(github, run)
        if job is None:
            print(f'{run["name"]}: stopping, {reason}')
            return
        print(f'{run["name"]}: rerunning "{job["name"]}" after attempt {run["run_attempt"]}, {reason}',
              flush=True)
        if dry_run:
            return
        github.rerun(job['id'])
        run = wait_for(github, run_id, run['run_attempt'] + 1, sleep)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument('run_id', type=int)
    parser.add_argument('--dry-run', action='store_true')
    arguments = parser.parse_args()
    retry(GitHub(os.environ['GITHUB_REPOSITORY']), arguments.run_id, arguments.dry_run)
