using System;
using System.Windows.Forms;

namespace OpenNest.Forms
{
    public partial class TimingForm : Form
    {
        public TimingForm()
        {
            InitializeComponent();
        }

        public Units Units { get; set; }

        public void SetCutTime(TimeSpan timeSpan)
        {
            cutTimeLabel.Text = GetTimeMsg(timeSpan);
        }

        public void SetCutDistance(double dist)
        {
            cutDistanceLabel.Text = CutTimeReport.DistanceText(dist, Units);
        }

        public void SetRapidDistance(double dist)
        {
            rapidDistanceLabel.Text = CutTimeReport.DistanceText(dist, Units);
        }

        public void SetIntersectionCount(int count)
        {
            interectionsLabel.Text = count.ToString();
        }

        public void SetPierceCount(int count)
        {
            piercesLabel.Text = count.ToString();
        }

        public void SetCutParameters(CutParameters cutparams)
        {
            feedrateLabel.Text = CutTimeReport.RateText(cutparams.Feedrate, Units);
            rapidLabel.Text = CutTimeReport.RateText(cutparams.RapidTravelRate, Units);
            pierceTimeLabel.Text = GetTimeMsg(cutparams.PierceTime);
        }

        /// <summary>Shows everything <paramref name="report"/> holds, in its units.</summary>
        public void SetReport(CutTimeReport report)
        {
            Units = report.Units;
            cutTimeLabel.Text = report.CutTimeText;
            cutDistanceLabel.Text = report.CutDistanceText;
            rapidDistanceLabel.Text = report.RapidDistanceText;
            interectionsLabel.Text = report.IntersectionCountText;
            piercesLabel.Text = report.PierceCountText;
            feedrateLabel.Text = report.FeedrateText;
            rapidLabel.Text = report.RapidText;
            pierceTimeLabel.Text = report.PierceTimeText;
        }

        public static string GetTimeMsg(TimeSpan time) => CutTimeReport.FormatTime(time);
    }
}
