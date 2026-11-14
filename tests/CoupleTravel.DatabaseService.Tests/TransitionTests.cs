using CoupleTravel.Contracts;
using CoupleTravel.DatabaseService.Repositories;
using Xunit;
namespace CoupleTravel.DatabaseService.Tests;

public sealed class TransitionTests
{
    [Theory]
    [InlineData(JobStatus.Completed)]
    [InlineData(JobStatus.Cancelled)]
    [InlineData(JobStatus.Failed)]
    public void TerminalStatesCannotTransition(JobStatus from)
    {
        foreach (var next in Enum.GetValues<JobStatus>()) Assert.False(JobTransitions.Allowed(from, next));
    }
    [Fact]
    public void StagesAreSequential()
    {
        Assert.True(JobTransitions.Allowed(JobStatus.Queued, JobStatus.PreparingResearch));
        Assert.True(JobTransitions.Allowed(JobStatus.RankingDestinations, JobStatus.Completed));
        Assert.False(JobTransitions.Allowed(JobStatus.PreparingResearch, JobStatus.Completed));
        Assert.True(JobTransitions.Allowed(JobStatus.CollectingSources, JobStatus.Cancelled));
        Assert.True(JobTransitions.Allowed(JobStatus.EvaluatingSources, JobStatus.Failed));
    }
}

