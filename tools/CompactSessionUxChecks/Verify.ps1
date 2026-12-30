[CmdletBinding()]
param([string]$SptRoot = 'D:\SPT41')

# Runs CompactSessionUxChecks and then mutants of the session strip (ArenaSessionStripText.cs, which the program
# compiles, and ArenaSessionBanner.cs, which it reads as text). Each must fail its named assertion.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $repo 'tools/Invoke-ArenaSourceChecks.ps1')

$text = Join-Path $repo 'ArenaMode.Client/Session/ArenaSessionStripText.cs'
$banner = Join-Path $repo 'ArenaMode.Client/Session/ArenaSessionBanner.cs'
$faults = @(
    @{ Name='active-shops-not-said'; Path=$text; Property='ProductionStripTextSource';
       Find='Protocol.ArenaShopsActive => ShopsActive,'; Replace='Protocol.ArenaShopsActive => null,';
       Failure='published Arena shops add their line' },
    @{ Name='failed-shops-said-as-active'; Path=$text; Property='ProductionStripTextSource';
       Find='Protocol.ArenaShopsFailed => ShopsFailed,'; Replace='Protocol.ArenaShopsFailed => ShopsActive,';
       Failure='failed Arena shops say so' },
    @{ Name='single-line-shrunk'; Path=$text; Property='ProductionStripTextSource';
       Find='(Session, SingleLineSize)'; Replace='(Session, TwoLineSize)';
       Failure='without a second line the strip keeps its single line at 13 pt' },
    @{ Name='two-lines-at-full-size'; Path=$text; Property='ProductionStripTextSource';
       Find='second, TwoLineSize)'; Replace='second, SingleLineSize)';
       Failure='both lines are 11 pt' },
    @{ Name='asks-although-answered'; Path=$text; Property='ProductionStripTextSource';
       Find='!answerKnown && '; Replace='';
       Failure='the strip never asks once an answer is known' },
    @{ Name='asks-without-pause'; Path=$text; Property='ProductionStripTextSource';
       Find='now - lastAsk >= AskIntervalSeconds'; Replace='now - lastAsk >= 0f';
       Failure='two asks of the strip are at least ten seconds apart' },
    @{ Name='asks-without-limit'; Path=$text; Property='ProductionStripTextSource';
       Find='asked < MaxAsks && '; Replace='';
       Failure='the strip asks at most three times in a process' },
    @{ Name='banner-ignores-the-ping'; Path=$banner; Environment='ARENA_SESSION_BANNER_SOURCE';
       Find='ArenaSessionStripText.Status(ArenaServerClient.ArenaShops)'; Replace='ArenaSessionStripText.Status(null)';
       Failure='the strip''s text and size follow what the ping said about the shops' },
    @{ Name='banner-keeps-the-size'; Path=$banner; Environment='ARENA_SESSION_BANNER_SOURCE';
       Find='_status.fontSize = size;'; Replace='';
       Failure='the strip changes its size together with its text' },
    @{ Name='banner-does-not-count-asks'; Path=$banner; Environment='ARENA_SESSION_BANNER_SOURCE';
       Find='_asks++;'; Replace='';
       Failure='it counts and times every ask' }
)

Test-ArenaSourceFaults -Project (Join-Path $PSScriptRoot 'CompactSessionUxChecks.csproj') `
    -Token 'COMPACT_SESSION_UX_CHECKS_PASSED' -Properties @("-p:SPTPath=$SptRoot") -Faults $faults `
    -FailurePrefix '' -RequireSingleSite
